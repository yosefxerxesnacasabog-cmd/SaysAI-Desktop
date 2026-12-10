using System.Text.Json.Serialization;

namespace SaysAI.Teacher.Application;

// Every constructor parameter is required on the wire, including nullable fields.
public sealed record EvidencePackage(
    [property: JsonPropertyName("schemaVersion")] int SchemaVersion,
    [property: JsonPropertyName("classSectionId")] Guid ClassSectionId,
    [property: JsonPropertyName("assessmentId")] Guid AssessmentId,
    [property: JsonPropertyName("students")] IReadOnlyList<EvidenceStudent> Students);

public sealed record EvidenceStudent(
    [property: JsonPropertyName("externalStudentId")] string ExternalStudentId,
    [property: JsonPropertyName("displayName")] string DisplayName,
    [property: JsonPropertyName("session")] EvidenceSession? Session);

public sealed record EvidenceSession(
    [property: JsonPropertyName("externalSessionId")] string ExternalSessionId,
    [property: JsonPropertyName("status")] AttemptStatus Status,
    [property: JsonPropertyName("hasSavedAnswers")] bool HasSavedAnswers,
    [property: JsonPropertyName("startedAt")] DateTimeOffset StartedAt,
    [property: JsonPropertyName("submittedAt")] DateTimeOffset? SubmittedAt,
    [property: JsonPropertyName("conversation")] IReadOnlyList<EvidenceTurn> Conversation,
    [property: JsonPropertyName("rubricScores")] IReadOnlyList<EvidenceRubricScore> RubricScores,
    [property: JsonPropertyName("aiSummary")] string? AiSummary,
    [property: JsonPropertyName("aiSuggestedPoints")] decimal? AiSuggestedPoints);

public sealed record EvidenceTurn(
    [property: JsonPropertyName("position")] int Position,
    [property: JsonPropertyName("speaker")] TranscriptSpeaker Speaker,
    [property: JsonPropertyName("text")] string Text);

public sealed record EvidenceRubricScore(
    [property: JsonPropertyName("criterionId")] Guid CriterionId,
    [property: JsonPropertyName("suggestedPoints")] decimal SuggestedPoints,
    [property: JsonPropertyName("evidence")] string? Evidence);

public sealed record EvidenceValidationError(string Path, string Code, string Message);

public sealed record EvidenceParseResult(EvidencePackage? Package, IReadOnlyList<EvidenceValidationError> Errors)
{
    public bool IsValid => Package is not null && Errors.Count == 0;
}

public enum EvidenceImportStatus { Rejected, Unchanged, Imported }

// B05 must validate again at this trust boundary, then return only after commit.
public interface IAssessmentEvidenceImport
{
    Task<EvidenceImportOutcome> ImportAsync(Guid assessmentId, EvidencePackage package,
        CancellationToken cancellationToken = default);
}

public sealed record EvidenceImportOutcome(EvidenceImportStatus Status, int CreatedSessions,
    int UpdatedSessions, int UnchangedSessions, IReadOnlyList<EvidenceValidationError> Errors);
