namespace SaysAI.Teacher.Application;

public enum AttemptStatus
{
    NotAttempted,
    InProgress,
    Submitted
}

public enum TranscriptSpeaker
{
    Prompt,
    Student
}

public sealed record AttemptCounts(int NotAttempted, int InProgress, int Submitted);

public sealed record StudentAssessmentRow(Guid StudentId, string StudentName, AttemptStatus Status, bool Reviewed);

public sealed record AssessmentRosterPage(
    AttemptCounts Counts,
    int Page,
    int TotalStudents,
    IReadOnlyList<StudentAssessmentRow> Students)
{
    public const int PageSize = 10;
    public int FilteredTotalStudents { get; init; } = TotalStudents;
}

public sealed record RubricResult(string Criterion, decimal MaxPoints, decimal SuggestedPoints, string? Evidence)
{
    public Guid? CriterionId { get; init; }
    public bool HasSuggestedPoints { get; init; } = true;
    public decimal? AvailableSuggestedPoints => HasSuggestedPoints ? SuggestedPoints : null;
}
public sealed record TranscriptTurn(int Position, TranscriptSpeaker Speaker, string Text);
public sealed record TeacherDecision(decimal FinalPoints, string? Feedback, DateTimeOffset ReviewedAt)
{
    public IReadOnlyDictionary<Guid, decimal>? CriterionScores { get; init; }
}

public sealed record SaveTeacherDecision(decimal FinalPoints, string? Feedback)
{
    public IReadOnlyDictionary<Guid, decimal>? CriterionScores { get; init; }
}

public sealed record StudentAssessmentResult(
    StudentAssessmentRow Student,
    Guid? SessionId,
    DateTimeOffset? StartedAt,
    DateTimeOffset? SubmittedAt,
    IReadOnlyList<RubricResult> Rubric,
    IReadOnlyList<TranscriptTurn> Conversation,
    string? AiSummary,
    decimal? AiSuggestedPoints,
    TeacherDecision? Decision);

// Compatible read-only capability alongside the complete IAssessmentResults service.
public interface IAssessmentResultReads
{
    Task<AssessmentRosterPage> GetRosterAsync(Guid assessmentId, int page, CancellationToken cancellationToken = default);
    Task<StudentAssessmentResult> GetAsync(Guid assessmentId, Guid studentId, CancellationToken cancellationToken = default);
}

public interface IAssessmentResults : IAssessmentResultReads
{
    Task<TeacherDecision> SaveDecisionAsync(Guid sessionId, SaveTeacherDecision request, CancellationToken cancellationToken = default);
}
