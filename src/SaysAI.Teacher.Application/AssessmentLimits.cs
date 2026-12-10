namespace SaysAI.Teacher.Application;

public static class AssessmentLimits
{
    public const decimal MaximumStoredPoints = 99_999_999.99m; // numeric(10,2)
    public const long MaximumMaterialBytes = 10_485_760;
    public const long MaximumAggregateMaterialBytes = 52_428_800;
    public const int ExternalIdentifierLength = 120;
    public const int StudentDisplayNameLength = 160;

    public static bool IsStoredPoints(decimal value) => value >= 0 &&
        value <= MaximumStoredPoints && decimal.Round(value, 2) == value;

    public static bool IsSupportedMaterial(string fileName) =>
        Path.GetExtension(fileName).ToLowerInvariant() is ".pdf" or ".docx" or ".pptx" or ".txt";

    // Services must call this before resolving/copying a saved rubric in B03.
    public static void ValidateRubricSelection(CreateAssessment request)
    {
        if (request.Criteria is null || request.ReusableRubricId == Guid.Empty ||
            (request.ReusableRubricId.HasValue ? request.Criteria.Count != 0 : request.Criteria.Count == 0))
            throw new TeacherRequestException("Choose either custom criteria or one saved rubric.", "Criteria");
    }
}
