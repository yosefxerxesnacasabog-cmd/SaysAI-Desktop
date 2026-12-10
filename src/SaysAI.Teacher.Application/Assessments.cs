namespace SaysAI.Teacher.Application;

public sealed record RubricCriterionInput(string Name, string Description, decimal MaxPoints);
public sealed record AssessmentQuestionInput(string Text);
public sealed record LearningMaterialInput(string FileName, string ContentType, ReadOnlyMemory<byte> Content);

public sealed record CreateAssessment(
    string Title,
    string Description,
    DateTimeOffset Deadline,
    IReadOnlyList<RubricCriterionInput> Criteria,
    IReadOnlyList<AssessmentQuestionInput> Questions,
    IReadOnlyList<LearningMaterialInput> Materials)
{
    public Guid? ReusableRubricId { get; init; }
}

public sealed record EditAssessment(string Description, DateTimeOffset Deadline);

public sealed record AssessmentSummary(Guid Id, Guid ClassSectionId, string Title, string Description, DateTimeOffset Deadline);

public interface IAssessments
{
    Task<IReadOnlyList<AssessmentSummary>> ListAsync(Guid classSectionId, CancellationToken cancellationToken = default);
    Task<AssessmentSummary> CreateAsync(Guid classSectionId, CreateAssessment request, CancellationToken cancellationToken = default);
    Task<AssessmentSummary> EditAsync(Guid assessmentId, EditAssessment request, CancellationToken cancellationToken = default);
}

public sealed record AssessmentDeletePreview(Guid AssessmentId, int AnsweredStudentCount, string ImpactToken);

public interface IAssessmentDeletion
{
    Task<AssessmentDeletePreview> PreviewAsync(Guid assessmentId, CancellationToken cancellationToken = default);

    // A returned preview requests fresh confirmation. Null means the transaction committed.
    Task<AssessmentDeletePreview?> ConfirmAsync(AssessmentDeletePreview preview, CancellationToken cancellationToken = default);
}
