using Microsoft.EntityFrameworkCore;
using Npgsql;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Data;

internal static class DataRules
{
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
