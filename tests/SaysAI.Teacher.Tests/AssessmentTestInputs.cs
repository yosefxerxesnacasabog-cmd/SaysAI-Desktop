using System.IO.Compression;
using System.Text;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Tests;

internal static class AssessmentTestInputs
{
    // ZIP stores wall-clock timestamps at two-second precision; keep every entry reproducible.
    private static readonly DateTimeOffset OfficeEntryTimestamp = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    internal static CreateAssessment Valid() => new(" Plant explanation ", " Explain the role of sunlight. ",
        new DateTimeOffset(2026, 1, 1, 9, 30, 0, TimeSpan.FromHours(8)),
        [new("Understanding", "Explains the concept", 10.25m), new("Clarity", "Organizes the answer", 5.5m)],
        [new(" Why do plants need light? "), new("How does this affect growth?")], []);

    internal static LearningMaterialInput[] Materials() =>
    [
        new("guide.pdf", "application/pdf", Pdf()),
        new("guide.docx", "application/vnd.openxmlformats-officedocument.wordprocessingml.document", Office("docx")),
        new("slides.pptx", "application/vnd.openxmlformats-officedocument.presentationml.presentation", Office("pptx")),
        new("notes.txt", "text/plain", Encoding.UTF8.GetBytes("Fictional assessment notes.\nExplain sunlight and growth. 🌱"))
    ];

    private static byte[] Pdf()
    {
        var text = new StringBuilder("%PDF-1.7\n");
        string[] objects = ["<< /Type /Catalog /Pages 2 0 R >>", "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Resources <<>> /Contents 4 0 R >>", "<< /Length 0 >>\nstream\nendstream"];
        var offsets = new List<int>();
        for (int i = 0; i < objects.Length; i++) { offsets.Add(text.Length); text.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n"); }
        int xref = text.Length;
        text.Append("xref\n0 5\n0000000000 65535 f \n");
        foreach (int offset in offsets) text.Append($"{offset:0000000000} 00000 n \n");
        text.Append($"trailer\n<< /Size 5 /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return Encoding.ASCII.GetBytes(text.ToString());
    }

    internal static byte[] Office(string type, string? fault = null)
    {
        bool docx = type == "docx";
        string part = docx ? "word/document.xml" : "ppt/presentation.xml";
        string mainType = docx ? "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"
            : "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml";
        using var buffer = new MemoryStream();
        using (var zip = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string name, string text)
            {
                if (fault == "oversized-metadata" && name == "[Content_Types].xml") text += new string(' ', 262_145);
                var entry = zip.CreateEntry(name);
                entry.LastWriteTime = OfficeEntryTimestamp;
                using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
                writer.Write(text);
            }
            Add("[Content_Types].xml", fault == "dtd" ? "<!DOCTYPE Types [<!ENTITY x 'bad'>]><Types/>" :
                $"<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/><Override PartName=\"/{part}\" ContentType=\"{(fault == "wrong-type" ? "application/octet-stream" : mainType)}\"/></Types>");
            if (fault != "missing-relationships") Add("_rels/.rels",
                $"<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"><Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"{part}\"{(fault == "external" ? " TargetMode=\"External\"" : "")}/></Relationships>");
            if (fault != "missing-main") Add(part, fault == "bad-xml" ? "<broken" : fault == "bad-body" ?
                "<document xmlns=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><broken></document>" : docx ?
                "<document xmlns=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><body><p><r><t>Fictional notes</t></r></p></body></document>" :
                "<presentation xmlns=\"http://schemas.openxmlformats.org/presentationml/2006/main\"><sldSz cx=\"9144000\" cy=\"6858000\"/><notesSz cx=\"6858000\" cy=\"9144000\"/></presentation>");
            if (fault == "duplicate") Add(part, "<duplicate/>");
            if (fault == "traversal") Add("../bad.xml", "<bad/>");
            if (fault == "macro") Add("word/vbaProject.bin", "fictional macro placeholder");
        }
        return buffer.ToArray();
    }
}
