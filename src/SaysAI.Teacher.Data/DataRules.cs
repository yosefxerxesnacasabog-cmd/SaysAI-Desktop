using Microsoft.EntityFrameworkCore;
using Npgsql;
using System.Text;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Data;

internal static class DataRules
{
    public static string? LiteralContainsPattern(string? search)
    {
        if (string.IsNullOrWhiteSpace(search)) return null;
        if (search.Contains('\0')) throw new TeacherRequestException("Search must not contain NUL characters.", "Search");
        try { _ = new UTF8Encoding(false, true).GetByteCount(search); }
        catch (EncoderFallbackException) { throw new TeacherRequestException("Search must contain valid Unicode.", "Search"); }
        return "%" + search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
    }

    public static string RequiredText(string value, int limit, string field)
    {
        string? trimmed = value?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > limit)
            throw new TeacherRequestException($"Enter between 1 and {limit} characters.", field);

        return trimmed;
    }

    public static bool IsUniqueViolation(DbUpdateException exception, string constraintName) =>
        exception.InnerException is PostgresException
        {
            SqlState: PostgresErrorCodes.UniqueViolation,
            ConstraintName: var actualName
        } && actualName == constraintName;
}
