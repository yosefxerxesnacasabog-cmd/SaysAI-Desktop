using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Platform.Storage;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Desktop;

internal static class LearningMaterialFiles
{
    public const int MaxFileMiB = (int)(AssessmentLimits.MaximumMaterialBytes / (1024 * 1024));
    public const int MaxAssessmentMiB = (int)(AssessmentLimits.MaximumAggregateMaterialBytes / (1024 * 1024));
    public static readonly string LimitHint = $"Up to {MaxFileMiB} MiB per file and {MaxAssessmentMiB} MiB per assessment.";

    private const int MaxFileBytes = MaxFileMiB * 1024 * 1024;
    private const int MaxAssessmentBytes = MaxAssessmentMiB * 1024 * 1024;

    public static async Task<LearningMaterialInput[]> ReadAsync(IReadOnlyList<IStorageFile> files, long attachedBytes)
    {
        long reportedTotal = attachedBytes;
        foreach (var file in files)
        {
            if (!AssessmentLimits.IsSupportedMaterial(file.Name))
                throw new TeacherRequestException("Choose a PDF, DOCX, PPTX, or UTF-8 TXT learning material.");
            try
            {
                var properties = await file.GetBasicPropertiesAsync();
                if (properties.Size is { } size)
                {
                    CheckSize(file.Name, size, reportedTotal);
                    reportedTotal += (long)size;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw FileAccessError(file.Name);
            }
        }

        var materials = new List<LearningMaterialInput>(files.Count);
        foreach (var file in files)
        {
            var content = await ReadFileAsync(file, attachedBytes);
            materials.Add(new LearningMaterialInput(file.Name, MediaType(file.Name), content));
            attachedBytes += content.Length;
        }
        return materials.ToArray();
    }

    private static async Task<byte[]> ReadFileAsync(IStorageFile file, long attachedBytes)
    {
        try
        {
            await using var stream = await file.OpenReadAsync();
            return await ReadContentAsync(stream, file.Name, attachedBytes);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw FileAccessError(file.Name);
        }
    }

    private static async Task<byte[]> ReadContentAsync(Stream stream, string fileName, long attachedBytes)
    {
        if (stream.CanSeek)
            CheckSize(fileName, (ulong)Math.Max(0, stream.Length - stream.Position), attachedBytes);

        int limit = (int)Math.Clamp(MaxAssessmentBytes - attachedBytes, 0, MaxFileBytes);
        using var content = new MemoryStream();
        var buffer = new byte[64 * 1024];
        while (true)
        {
            // Probe at most one byte beyond the allowance when the size is unavailable or stale.
            int read = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, limit - (int)content.Length + 1)));
            if (read == 0)
                return content.ToArray();

            CheckSize(fileName, (ulong)(content.Length + read), attachedBytes);
            content.Write(buffer, 0, read);
        }
    }

    private static void CheckSize(string fileName, ulong size, long attachedBytes)
    {
        if (size > MaxFileBytes)
            throw new TeacherRequestException($"“{fileName}” exceeds the {MaxFileMiB} MiB limit per file. Choose a smaller file.");
        if (attachedBytes + (long)size > MaxAssessmentBytes)
            throw new TeacherRequestException(
                $"Adding “{fileName}” would exceed the {MaxAssessmentMiB} MiB limit per assessment. Remove an attachment or choose a smaller file.");
    }

    private static TeacherRequestException FileAccessError(string fileName) =>
        new($"Could not read “{fileName}”. Check access and choose the file again.");

    private static string MediaType(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".txt" => "text/plain",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        _ => "application/octet-stream"
    };
}
