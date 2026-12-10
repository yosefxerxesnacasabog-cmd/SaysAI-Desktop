using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Data;

public sealed class TeacherAccount
{
    public Guid Id { get; set; }
    public required string Gmail { get; set; }
    public required string TeacherIdNumber { get; set; }
    public required string FirstName { get; set; }
    public string? MiddleName { get; set; }
    public required string LastName { get; set; }
    public required string PasswordHash { get; set; }
}

public sealed class ClassSection
{
    public Guid Id { get; set; }
    public Guid TeacherId { get; set; }
    public required string SectionName { get; set; }
    public required string Subject { get; set; }
    public required string GradeLevel { get; set; }
    public required string InviteCode { get; set; }
}

public sealed class Student
{
    public Guid Id { get; set; }
    public required string ExternalId { get; set; }
    public required string Name { get; set; }
}

public sealed class Enrollment
{
    public Guid ClassSectionId { get; set; }
    public Guid StudentId { get; set; }
}

public sealed class Assessment
{
    public Guid Id { get; set; }
    public Guid ClassSectionId { get; set; }
    public required string Title { get; set; }
    public required string Description { get; set; }
    public DateTimeOffset Deadline { get; set; }
}

public sealed class ReusableRubric
{
    public Guid Id { get; set; }
    public Guid TeacherId { get; set; }
    public required string Title { get; set; }
    public List<ReusableRubricCriterion> Criteria { get; } = [];
}

public sealed class ReusableRubricCriterion
{
    public Guid RubricId { get; set; }
    public int Position { get; set; }
    public required string Name { get; set; }
    public required string Description { get; set; }
    public decimal MaxPoints { get; set; }
}

public sealed class RubricCriterion
{
    public Guid Id { get; set; }
    public Guid AssessmentId { get; set; }
    public int Position { get; set; }
    public required string Name { get; set; }
    public required string Description { get; set; }
    public decimal MaxPoints { get; set; }
}

public sealed class AssessmentQuestion
{
    public Guid Id { get; set; }
    public Guid AssessmentId { get; set; }
    public int Position { get; set; }
    public required string Text { get; set; }
}

public sealed class LearningMaterial
{
    public Guid Id { get; set; }
    public Guid AssessmentId { get; set; }
    public required string FileName { get; set; }
    public required string ContentType { get; set; }
    public required byte[] Content { get; set; }
}

public sealed class AssessmentSession
{
    public Guid Id { get; set; }
    public Guid AssessmentId { get; set; }
    public Guid ClassSectionId { get; set; }
    public Guid StudentId { get; set; }
    public string? ExternalId { get; set; }
    public AttemptStatus Status { get; set; } = AttemptStatus.InProgress;
    public bool HasSavedAnswers { get; set; }
    public DateTimeOffset StartedAt { get; set; }
    public DateTimeOffset? SubmittedAt { get; set; }
    public string? AiSummary { get; set; }
    public decimal? AiSuggestedPoints { get; set; }
}

public sealed class TranscriptEntry
{
    public Guid SessionId { get; set; }
    public int Position { get; set; }
    public TranscriptSpeaker Speaker { get; set; }
    public required string Text { get; set; }
}

public sealed class SessionRubricScore
{
    public Guid SessionId { get; set; }
    public Guid AssessmentId { get; set; }
    public Guid CriterionId { get; set; }
    public decimal SuggestedPoints { get; set; }
    public string? Evidence { get; set; }
}

public sealed class TeacherReview
{
    public Guid SessionId { get; set; }
    public Guid TeacherId { get; set; }
    public decimal FinalPoints { get; set; }
    public string? CriterionScoresJson { get; set; }
    public string? Feedback { get; set; }
    public DateTimeOffset ReviewedAt { get; set; }
}
