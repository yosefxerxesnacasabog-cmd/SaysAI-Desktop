using System.Buffers;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace SaysAI.Teacher.Application;

/// <summary>Bounded format checks, not a document renderer or malware scanner.</summary>
public static class LearningMaterialValidation
{
    private const int MaximumZipEntries = 4096;
    private const int MaximumMetadataBytes = 262_144;
    private const string ContentTypesNamespace = "http://schemas.openxmlformats.org/package/2006/content-types";
    private const string RelationshipsNamespace = "http://schemas.openxmlformats.org/package/2006/relationships";
    private const string OfficeRelationship = "http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument";

    public static void ValidateSizes(IEnumerable<long> actualLengths)
    {
        long total = 0;
        int index = 0;
        foreach (long length in actualLengths)
        {
            if (length <= 0 || length > AssessmentLimits.MaximumMaterialBytes)
                throw new TeacherRequestException("File must contain 1 to 10,485,760 bytes.", $"Materials[{index}].Content");
            if (length > AssessmentLimits.MaximumAggregateMaterialBytes - total)
                throw new TeacherRequestException("Materials must total at most 52,428,800 bytes.", "Materials");
            total += length;
            index++;
        }
    }

    // Return the canonical MIME type only after the content and extension agree.
    public static string Validate(LearningMaterialInput material, string field, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string? fileName = material.FileName?.Trim();
        if (string.IsNullOrWhiteSpace(fileName) || fileName.Length > 255 ||
            fileName.IndexOfAny(['/', '\\', ':']) >= 0 || fileName.Any(char.IsControl))
            throw new TeacherRequestException("Supply a filename of at most 255 characters without a path or control characters.", field + ".FileName");
        try { _ = new UTF8Encoding(false, true).GetByteCount(fileName); }
        catch (EncoderFallbackException) { throw new TeacherRequestException("Filename contains invalid Unicode.", field + ".FileName"); }
        string extension = Path.GetExtension(fileName).ToLowerInvariant();
        string expected = extension switch
        {
            ".pdf" => "application/pdf",
            ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
            ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
            ".txt" => "text/plain",
            _ => throw new TeacherRequestException("Use PDF, DOCX, PPTX or TXT.", field + ".FileName")
        };
        string? declared = material.ContentType?.Trim();
        if (!string.Equals(declared, expected, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(declared, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
            throw new TeacherRequestException("Content type must match the file format (or application/octet-stream for content detection).", field + ".ContentType");
        if (material.Content.Length <= 0 || material.Content.Length > AssessmentLimits.MaximumMaterialBytes)
            throw new TeacherRequestException("File must contain 1 to 10,485,760 bytes.", field + ".Content");

        bool valid;
        try
        {
            valid = extension switch
            {
                ".pdf" => IsPdf(material.Content.Span),
                ".txt" => IsText(material.Content.Span, cancellationToken),
                _ => IsOffice(material.Content, extension, cancellationToken)
            };
        }
        catch (InvalidDataException) { valid = false; }
        catch (XmlException) { valid = false; }
        if (!valid)
            throw new TeacherRequestException("File content does not match the supported format or exceeds format-validation resource limits.", field + ".Content");
        return expected;
    }

    private static bool IsPdf(ReadOnlySpan<byte> bytes) => bytes.Length >= 9 &&
        bytes[..5].SequenceEqual("%PDF-"u8) &&
        ((bytes[5] == '1' && bytes[6] == '.' && bytes[7] is >= (byte)'0' and <= (byte)'7') ||
         (bytes[5] == '2' && bytes[6] == '.' && bytes[7] == '0')) && bytes[8] is 10 or 13;

    private static bool IsText(ReadOnlySpan<byte> bytes, CancellationToken cancellationToken)
    {
        if (bytes.StartsWith(new byte[] { 0xEF, 0xBB, 0xBF })) bytes = bytes[3..];
        if (bytes.IsEmpty) return false;
        int checkedBytes = 0;
        while (!bytes.IsEmpty)
        {
            if ((checkedBytes++ & 4095) == 0) cancellationToken.ThrowIfCancellationRequested();
            if (Rune.DecodeFromUtf8(bytes, out var rune, out int consumed) != OperationStatus.Done ||
                (Rune.IsControl(rune) && rune.Value is not (9 or 10 or 12 or 13))) return false;
            bytes = bytes[consumed..];
        }
        return true;
    }

    private static bool IsOffice(ReadOnlyMemory<byte> content, string extension, CancellationToken cancellationToken)
    {
        // MemoryStream is read-only; no extraction and only bounded XML parts are decompressed.
        if (!MemoryMarshal.TryGetArray(content, out var array)) array = new(content.ToArray());
        using var stream = new MemoryStream(array.Array!, array.Offset, array.Count, writable: false);
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);
        if (zip.Entries.Count > MaximumZipEntries) return false;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!names.Add(entry.FullName) || entry.FullName.StartsWith('/') || entry.FullName.Contains('\\') ||
                entry.FullName.Split('/').Any(part => part is "." or "..") ||
                entry.FullName.EndsWith("vbaProject.bin", StringComparison.OrdinalIgnoreCase)) return false;
        }
        bool docx = extension == ".docx";
        string part = docx ? "word/document.xml" : "ppt/presentation.xml";
        string mainType = docx ? "application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"
            : "application/vnd.openxmlformats-officedocument.presentationml.presentation.main+xml";
        var types = ReadMetadata(zip.GetEntry("[Content_Types].xml"));
        var relationships = ReadMetadata(zip.GetEntry("_rels/.rels"));
        XNamespace ct = ContentTypesNamespace, rel = RelationshipsNamespace;
        if (types?.Root?.Name != ct + "Types" || relationships?.Root?.Name != rel + "Relationships") return false;
        if (types.Descendants().Attributes("ContentType").Any(a =>
            a.Value.Contains("macroEnabled", StringComparison.OrdinalIgnoreCase) ||
            a.Value.Contains("vbaProject", StringComparison.OrdinalIgnoreCase))) return false;
        var overrides = types.Root.Elements(ct + "Override").Where(e => (string?)e.Attribute("PartName") == "/" + part).ToArray();
        if (overrides.Length != 1 || (string?)overrides[0].Attribute("ContentType") != mainType) return false;
        var office = relationships.Root.Elements(rel + "Relationship")
            .Where(e => (string?)e.Attribute("Type") is OfficeRelationship or "http://purl.oclc.org/ooxml/officeDocument/relationships/officeDocument").ToArray();
        if (office.Length != 1 || string.IsNullOrWhiteSpace((string?)office[0].Attribute("Id")) ||
            (string?)office[0].Attribute("TargetMode") is not (null or "Internal") ||
            ((string?)office[0].Attribute("Target"))?.TrimStart('/') != part) return false;
        var main = zip.GetEntry(part);
        // Main XML is bounded too: no unbounded expansion of a highly compressed package.
        if (main is null || main.Length > AssessmentLimits.MaximumMaterialBytes) return false;
        using var mainStream = main.Open();
        using var reader = XmlReader.Create(mainStream, XmlSettings(AssessmentLimits.MaximumMaterialBytes));
        reader.MoveToContent();
        bool validRoot = reader.LocalName == (docx ? "document" : "presentation") &&
            (docx ? reader.NamespaceURI is "http://schemas.openxmlformats.org/wordprocessingml/2006/main" or "http://purl.oclc.org/ooxml/wordprocessingml/main"
                : reader.NamespaceURI is "http://schemas.openxmlformats.org/presentationml/2006/main" or "http://purl.oclc.org/ooxml/presentationml/main");
        if (!validRoot) return false;
        while (reader.Read()) cancellationToken.ThrowIfCancellationRequested();
        return true;
    }

    private static XDocument? ReadMetadata(ZipArchiveEntry? entry)
    {
        if (entry is null || entry.Length > MaximumMetadataBytes) return null;
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, XmlSettings(MaximumMetadataBytes));
        return XDocument.Load(reader);
    }

    private static XmlReaderSettings XmlSettings(long limit) => new()
    {
        DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = limit,
        IgnoreComments = true, IgnoreProcessingInstructions = true
    };

}
