namespace SaysAI.Teacher.Application;

public sealed record AssessmentCriterionDetails(Guid Id, int Position, string Name, string Description, decimal MaxPoints);
public sealed record AssessmentQuestionDetails(Guid Id, int Position, string Text);
public sealed record LearningMaterialMetadata(Guid Id, string FileName, string ContentType, long ByteLength);
public sealed record AssessmentDetails(AssessmentSummary Assessment,
    IReadOnlyList<AssessmentCriterionDetails> Criteria,
    IReadOnlyList<AssessmentQuestionDetails> Questions,
    IReadOnlyList<LearningMaterialMetadata> Materials);

// Separate capability preserves all existing IAssessments implementers. B04 supplies the service.
public interface IAssessmentDetails
{
    Task<AssessmentDetails> GetAsync(Guid assessmentId, CancellationToken cancellationToken = default);
}
