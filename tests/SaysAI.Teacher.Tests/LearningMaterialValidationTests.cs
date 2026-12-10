using System.IO.Compression;
using System.Text;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Tests;

public sealed class LearningMaterialValidationTests
{
    [Theory]
    [InlineData("docx")]
    [InlineData("pptx")]
    public void Office_fixtures_are_byte_deterministic_with_fixed_entry_timestamps(string type)
    {
        byte[] original = AssessmentTestInputs.Office(type);
        byte[] regenerated = AssessmentTestInputs.Office(type);
        Assert.Equal(original, regenerated);
        using var archive = new ZipArchive(new MemoryStream(original), ZipArchiveMode.Read);
        Assert.NotEmpty(archive.Entries);
        Assert.All(archive.Entries, entry =>
            Assert.Equal(new DateTime(2026, 1, 1, 0, 0, 0), entry.LastWriteTime.DateTime));
    }

    [Fact]
    public void Accepts_supported_content_and_canonicalizes_only_after_validation()
    {
        foreach (var material in AssessmentTestInputs.Materials())
        {
            Assert.Equal(material.ContentType, LearningMaterialValidation.Validate(material, "Materials[0]"));
            Assert.Equal(material.ContentType, LearningMaterialValidation.Validate(material with { ContentType = "application/octet-stream" }, "Materials[0]"));
            Assert.Equal(material.ContentType, LearningMaterialValidation.Validate(material with { FileName = material.FileName.ToUpperInvariant(), ContentType = material.ContentType.ToUpperInvariant() }, "Materials[0]"));
        }
    }

    [Theory]
    [InlineData("missing-relationships")]
    [InlineData("missing-main")]
    [InlineData("wrong-type")]
    [InlineData("external")]
    [InlineData("bad-xml")]
    [InlineData("bad-body")]
    [InlineData("duplicate")]
    [InlineData("traversal")]
    [InlineData("macro")]
    [InlineData("dtd")]
    [InlineData("oversized-metadata")]
    public void Rejects_invalid_office_packages(string fault)
    {
        var material = AssessmentTestInputs.Materials()[1] with { Content = AssessmentTestInputs.Office("docx", fault) };
        Assert.Equal("Materials[0].Content", Assert.Throws<TeacherRequestException>(() => LearningMaterialValidation.Validate(material, "Materials[0]")).Field);
    }

    [Theory]
    [InlineData("exe", "Materials[0].FileName")]
    [InlineData("mime", "Materials[0].ContentType")]
    [InlineData("empty", "Materials[0].Content")]
    [InlineData("filename-long", "Materials[0].FileName")]
    [InlineData("filename-path", "Materials[0].FileName")]
    [InlineData("filename-control", "Materials[0].FileName")]
    [InlineData("fake-pdf", "Materials[0].Content")]
    [InlineData("fake-zip", "Materials[0].Content")]
    [InlineData("binary-text", "Materials[0].Content")]
    [InlineData("invalid-utf8", "Materials[0].Content")]
    [InlineData("wrong-office", "Materials[0].Content")]
    public void Rejects_incompatible_materials_with_field_location(string scenario, string field)
    {
        var material = AssessmentTestInputs.Materials()[3];
        material = scenario switch
        {
            "exe" => material with { FileName = "bad.exe" }, "mime" => material with { ContentType = "application/pdf" },
            "empty" => material with { Content = ReadOnlyMemory<byte>.Empty },
            "filename-long" => material with { FileName = new string('x', 252) + ".txt" },
            "filename-path" => material with { FileName = "../notes.txt" },
            "filename-control" => material with { FileName = "notes\0.txt" },
            "fake-pdf" => material with { FileName = "bad.pdf", ContentType = "application/pdf" },
            "fake-zip" => material with { FileName = "bad.docx", ContentType = "application/octet-stream" },
            "binary-text" => material with { Content = new byte[] { 65, 0, 66 } },
            "invalid-utf8" => material with { Content = new byte[] { 0xFF, 0xFF } },
            "wrong-office" => material with { FileName = "bad.pptx", ContentType = "application/octet-stream", Content = AssessmentTestInputs.Office("docx") },
            _ => throw new ArgumentException(scenario)
        };
        Assert.Equal(field, Assert.Throws<TeacherRequestException>(() => LearningMaterialValidation.Validate(material, "Materials[0]")).Field);
    }

    [Fact]
    public void Size_limits_use_actual_lengths_with_inclusive_boundaries_and_bounded_accumulation()
    {
        long one = AssessmentLimits.MaximumMaterialBytes;
        LearningMaterialValidation.ValidateSizes([]);
        LearningMaterialValidation.ValidateSizes([one]);
        LearningMaterialValidation.ValidateSizes(Enumerable.Repeat(one, 5));
        Assert.Throws<TeacherRequestException>(() => LearningMaterialValidation.ValidateSizes([0]));
        Assert.Throws<TeacherRequestException>(() => LearningMaterialValidation.ValidateSizes([-1]));
        Assert.Throws<TeacherRequestException>(() => LearningMaterialValidation.ValidateSizes([one + 1]));
        Assert.Throws<TeacherRequestException>(() => LearningMaterialValidation.ValidateSizes(Enumerable.Repeat(one, 5).Append(1)));
        Assert.Throws<TeacherRequestException>(() => LearningMaterialValidation.ValidateSizes([long.MaxValue]));
        byte[] bytes = new byte[one + 1];
        Encoding.ASCII.GetBytes("%PDF-1.7\n").CopyTo(bytes, 0);
        Assert.Throws<TeacherRequestException>(() => LearningMaterialValidation.Validate(new("big.pdf", "application/pdf", bytes), "Materials[0]"));
        Assert.Equal("application/pdf", LearningMaterialValidation.Validate(new("boundary.pdf", "application/pdf", bytes.AsMemory(0, (int)one)), "Materials[0]"));
    }
}
