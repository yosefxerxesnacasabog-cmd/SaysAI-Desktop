using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Desktop;

// Opt-in fixture for UI work while the PostgreSQL assessment and results services are pending.
internal sealed class DevelopmentAssessments(TeacherSession session) : IAssessments, IAssessmentResults, IAssessmentDeletion
{
    private sealed class Entry(Guid ownerId, AssessmentSummary summary, CreateAssessment content)
    {
        public Guid OwnerId { get; } = ownerId;
        public AssessmentSummary Summary { get; set; } = summary;
        public CreateAssessment Content { get; } = content;
        public Guid ImpactId { get; } = Guid.NewGuid();
        public StudentAssessmentResult[] Students { get; } = SeedStudents(content.Criteria);
    }

    private readonly Dictionary<Guid, Entry> entries = [];

    public Task<IReadOnlyList<AssessmentSummary>> ListAsync(Guid classSectionId, CancellationToken cancellationToken)
    {
        var ownerId = session.RequireTeacherId();
        return Task.FromResult<IReadOnlyList<AssessmentSummary>>(entries.Values
            .Where(entry => entry.OwnerId == ownerId && entry.Summary.ClassSectionId == classSectionId)
            .Select(entry => entry.Summary).ToArray());
    }

    public Task<AssessmentSummary> CreateAsync(Guid classSectionId, CreateAssessment request, CancellationToken cancellationToken)
    {
        var ownerId = session.RequireTeacherId();
        var summary = new AssessmentSummary(Guid.NewGuid(), classSectionId, request.Title, request.Description, request.Deadline);
        entries.Add(summary.Id, new Entry(ownerId, summary, request));
        return Task.FromResult(summary);
    }

    public Task<AssessmentSummary> EditAsync(Guid assessmentId, EditAssessment request, CancellationToken cancellationToken)
    {
        var entry = Find(assessmentId);
        entry.Summary = entry.Summary with { Description = request.Description, Deadline = request.Deadline };
        return Task.FromResult(entry.Summary);
    }

    public CreateAssessment GetContent(Guid assessmentId) => Find(assessmentId).Content;

    public Task<AssessmentRosterPage> GetRosterAsync(Guid assessmentId, int page, CancellationToken cancellationToken)
    {
        var roster = Find(assessmentId).Students;
        var counts = new AttemptCounts(
            roster.Count(item => item.Student.Status == AttemptStatus.NotAttempted),
            roster.Count(item => item.Student.Status == AttemptStatus.InProgress),
            roster.Count(item => item.Student.Status == AttemptStatus.Submitted));
        return Task.FromResult(new AssessmentRosterPage(counts, page, roster.Length,
            roster.Skip((page - 1) * AssessmentRosterPage.PageSize).Take(AssessmentRosterPage.PageSize)
                .Select(item => item.Student).ToArray()));
    }

    public Task<StudentAssessmentResult> GetAsync(Guid assessmentId, Guid studentId, CancellationToken cancellationToken) =>
        Task.FromResult(Find(assessmentId).Students.SingleOrDefault(item => item.Student.StudentId == studentId)
            ?? throw new TeacherRequestException("The selected student is unavailable."));

    public Task<TeacherDecision> SaveDecisionAsync(Guid sessionId, SaveTeacherDecision request, CancellationToken cancellationToken)
    {
        var ownerId = session.RequireTeacherId();
        foreach (var entry in entries.Values.Where(item => item.OwnerId == ownerId))
        {
            int index = Array.FindIndex(entry.Students, item => item.SessionId == sessionId);
            if (index < 0) continue;
            var result = entry.Students[index];
            if (result.Student.Status != AttemptStatus.Submitted)
                throw new TeacherRequestException("The student must submit before you can save a decision.");
            if (request.FinalPoints < 0 || request.FinalPoints > entry.Content.Criteria.Sum(item => item.MaxPoints))
                throw new TeacherRequestException("Final points must be within the assessment rubric total.");

            var decision = new TeacherDecision(request.FinalPoints, request.Feedback, DateTimeOffset.UtcNow)
                { CriterionScores = request.CriterionScores };
            entry.Students[index] = result with { Decision = decision, Student = result.Student with { Reviewed = true } };
            return Task.FromResult(decision);
        }

        throw new TeacherRequestException("The selected session is unavailable.");
    }

    public Task<AssessmentDeletePreview> PreviewAsync(Guid assessmentId, CancellationToken cancellationToken)
    {
        var entry = Find(assessmentId);
        return Task.FromResult(new AssessmentDeletePreview(assessmentId,
            entry.Students.Count(item => item.Conversation.Any(turn => turn.Speaker == TranscriptSpeaker.Student)),
            entry.ImpactId.ToString()));
    }

    public async Task<AssessmentDeletePreview?> ConfirmAsync(AssessmentDeletePreview preview, CancellationToken cancellationToken)
    {
        var current = await PreviewAsync(preview.AssessmentId, cancellationToken);
        if (current != preview) return current;
        entries.Remove(preview.AssessmentId);
        return null;
    }

    private Entry Find(Guid id)
    {
        var ownerId = session.RequireTeacherId();
        return entries.TryGetValue(id, out var entry) && entry.OwnerId == ownerId
            ? entry
            : throw new TeacherRequestException("The selected assessment is unavailable.");
    }

    private static StudentAssessmentResult[] SeedStudents(IReadOnlyList<RubricCriterionInput> criteria)
    {
        string[] names = ["Althea Abad", "Gabriel Aquino", "Sofia Bautista", "Miguel Cruz", "Isabella Dela Cruz", "Rafael Garcia",
            "Andrea Lopez", "Daniel Mendoza", "Patricia Reyes", "Joshua Santos", "Maria Villanueva"];
        var started = DateTimeOffset.UtcNow.AddMinutes(-10);
        var scores = criteria.Select(item =>
            new RubricResult(item.Name, item.MaxPoints, item.MaxPoints, "Fictional scoring evidence.")
                { CriterionId = Guid.NewGuid() }).ToArray();
        return Enumerable.Range(1, 11).Select(number =>
        {
            var status = number switch
            {
                2 => AttemptStatus.InProgress,
                3 or 11 => AttemptStatus.Submitted,
                _ => AttemptStatus.NotAttempted
            };
            var student = new StudentAssessmentRow(Guid.NewGuid(), names[number - 1], status, false);
            return status switch
            {
                AttemptStatus.Submitted => new StudentAssessmentResult(student, Guid.NewGuid(), started, started.AddMinutes(5),
                    scores, [new(1, TranscriptSpeaker.Prompt, "Explain your reasoning."), new(2, TranscriptSpeaker.Student, "Here is my example.")],
                    "Fictional summary of the submitted response.", scores.Sum(score => score.SuggestedPoints), null),
                AttemptStatus.InProgress => new StudentAssessmentResult(student, Guid.NewGuid(), started, null,
                    [], [new(1, TranscriptSpeaker.Student, "I have started my answer.")], null, null, null),
                _ => new StudentAssessmentResult(student, null, null, null, [], [], null, null, null)
            };
        }).ToArray();
    }
}
