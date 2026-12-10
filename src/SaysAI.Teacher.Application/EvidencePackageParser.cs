using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace SaysAI.Teacher.Application;

public static class EvidencePackageParser
{
    private static readonly JsonSerializerOptions Options = CreateOptions();

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = false,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            RespectRequiredConstructorParameters = true,
            MaxDepth = 64
        };
        options.Converters.Add(new ExactEnumConverter<AttemptStatus>());
        options.Converters.Add(new ExactEnumConverter<TranscriptSpeaker>());
        options.Converters.Add(new UtcTimestampConverter());
        options.Converters.Add(new ExactPointsConverter());
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }

    public static EvidenceParseResult Parse(string json)
    {
        ArgumentNullException.ThrowIfNull(json);
        try
        {
            if (json.Length > EvidenceIntakeRules.MaximumJsonBytes ||
                new UTF8Encoding(false, true).GetByteCount(json) > EvidenceIntakeRules.MaximumJsonBytes)
                return new(null, [new("$", "size", "JSON must not exceed 10,485,760 UTF-8 bytes.")]);
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 64 });
            var duplicates = new List<EvidenceValidationError>();
            FindDuplicateProperties(document.RootElement, "$", duplicates);
            if (duplicates.Count != 0) return new(null, duplicates);
            var package = JsonSerializer.Deserialize<EvidencePackage>(document.RootElement, Options);
            var errors = EvidencePackageValidator.Validate(package);
            return new(errors.Count == 0 ? package : null, errors);
        }
        catch (EncoderFallbackException)
        {
            return new(null, [new("$", "json", "JSON must contain valid Unicode.")]);
        }
        catch (JsonException exception)
        {
            // Do not echo source JSON (which could contain credentials or malicious fields).
            return new(null, [new(exception.Path ?? "$", "json", "Invalid JSON shape or value; check required fields, exact names, enum strings, UUIDs, points and timezone-aware timestamps.")]);
        }
    }

    // Count the typed package's canonical JSON without materializing an unbounded JSON string.
    internal static bool FitsEncodedLimit(EvidencePackage package)
    {
        using var stream = new SizeLimitedStream();
        try { JsonSerializer.Serialize(stream, package, Options); return true; }
        catch (SizeLimitException) { return false; }
    }

    private sealed class SizeLimitException : Exception;
    private sealed class SizeLimitedStream : Stream
    {
        private long size;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => size;
        public override long Position { get => size; set => throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer)
        {
            if (buffer.Length > EvidenceIntakeRules.MaximumJsonBytes - size) throw new SizeLimitException();
            size += buffer.Length;
        }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }

    public static string Serialize(EvidencePackage package)
    {
        if (EvidencePackageValidator.Validate(package).Count != 0)
            throw new ArgumentException("Package fails structural validation.", nameof(package));
        return JsonSerializer.Serialize(package, Options);
    }

    private static void FindDuplicateProperties(JsonElement element, string path, List<EvidenceValidationError> errors)
    {
        // JsonDocument can defer decoding invalid escaped UTF-16 until a string/name is read.
        if (element.ValueKind == JsonValueKind.String)
        {
            try { _ = element.GetString(); }
            catch (InvalidOperationException) { throw new JsonException("Invalid Unicode.", path, null, null); }
        }
        if (element.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in element.EnumerateObject())
            {
                string name;
                try { name = property.Name; }
                catch (InvalidOperationException) { throw new JsonException("Invalid Unicode.", path, null, null); }
                if (!names.Add(name))
                    errors.Add(new(path, "duplicateProperty", "Duplicate or case-ambiguous object property."));
                FindDuplicateProperties(property.Value, path + "." + name, errors);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            int i = 0;
            foreach (var item in element.EnumerateArray()) FindDuplicateProperties(item, $"{path}[{i++}]", errors);
        }
    }

    private sealed class ExactEnumConverter<T> : JsonConverter<T> where T : struct, Enum
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType == JsonTokenType.String && reader.GetString() is { } text &&
                Enum.TryParse<T>(text, ignoreCase: false, out var value) && Enum.IsDefined(value) &&
                Enum.GetName(value) == text)
                return value;
            throw new JsonException();
        }
        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) =>
            writer.WriteStringValue(Enum.GetName(value) ?? throw new JsonException());
    }

    private sealed class UtcTimestampConverter : JsonConverter<DateTimeOffset>
    {
        private static readonly Regex Format = new(
            @"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d{1,7})?(?:Z|[+-]\d{2}:\d{2})$", RegexOptions.CultureInvariant);
        public override DateTimeOffset Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.String || reader.GetString() is not { } text ||
                !Format.IsMatch(text) || !reader.TryGetDateTimeOffset(out var timestamp)) throw new JsonException();
            return timestamp.ToUniversalTime();
        }
        public override void Write(Utf8JsonWriter writer, DateTimeOffset value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToUniversalTime());
    }

    private sealed class ExactPointsConverter : JsonConverter<decimal>
    {
        public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.Number) throw new JsonException();
            using var number = JsonDocument.ParseValue(ref reader);
            string text = number.RootElement.GetRawText();
            var match = Regex.Match(text, @"^-?(\d+)(?:\.(\d+))?(?:[eE]([+-]?\d+))?$", RegexOptions.CultureInvariant);
            if (!match.Success) throw new JsonException();
            string digits = (match.Groups[1].Value + match.Groups[2].Value).TrimStart('0');
            if (digits.Length == 0) return 0;
            if (!int.TryParse(match.Groups[3].Success ? match.Groups[3].Value : "0", out int exponent))
                throw new JsonException();
            long scale = (long)match.Groups[2].Length - exponent;
            int trailingZeros = digits.Length - digits.TrimEnd('0').Length;
            if (scale - trailingZeros > 2 ||
                !decimal.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out decimal value))
                throw new JsonException();
            return value;
        }
        public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) => writer.WriteNumberValue(value);
    }
}
