using System.Data;
using Microsoft.EntityFrameworkCore;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Data;

internal sealed class PostgresAssessmentResults(IDbContextFactory<TeacherDbContext> database, TeacherSession session) : IAssessmentResultReads
{
    public async Task<AssessmentRosterPage> GetRosterAsync(Guid assessmentId, int page, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        if (assessmentId == Guid.Empty) throw new TeacherRequestException("Select an assessment.", nameof(assessmentId));
        if (page < 1) throw new TeacherRequestException("Page numbers start at 1.", nameof(page));
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        Guid classId = await OwnedClass(context, assessmentId, teacherId, cancellationToken);
        var roster = from e in context.Enrollments.AsNoTracking()
                     join student in context.Students.AsNoTracking() on e.StudentId equals student.Id
                     join attempt in context.AssessmentSessions.AsNoTracking().Where(s => s.AssessmentId == assessmentId)
                         on e.StudentId equals attempt.StudentId into attempts
                     from attempt in attempts.DefaultIfEmpty()
                     where e.ClassSectionId == classId
                     select new { student.Id, student.Name, Status = attempt == null ? AttemptStatus.NotAttempted : attempt.Status,
                         Reviewed = attempt != null && attempt.Status == AttemptStatus.Submitted && context.TeacherReviews.Any(r => r.SessionId == attempt.Id) };
        var counts = await roster.GroupBy(_ => 1).Select(g => new AttemptCounts(
            g.Count(s => s.Status == AttemptStatus.NotAttempted), g.Count(s => s.Status == AttemptStatus.InProgress),
            g.Count(s => s.Status == AttemptStatus.Submitted))).SingleOrDefaultAsync(cancellationToken) ?? new(0, 0, 0);
        long total = (long)counts.NotAttempted + counts.InProgress + counts.Submitted;
        if (total > int.MaxValue) throw new TeacherRequestException("Roster exceeds the supported count range.");
        long offset = (long)(page - 1) * AssessmentRosterPage.PageSize;
        var rows = offset >= total ? [] : await roster.OrderBy(s => s.Name).ThenBy(s => s.Id)
            .Skip((int)offset).Take(AssessmentRosterPage.PageSize)
            .Select(s => new StudentAssessmentRow(s.Id, s.Name, s.Status, s.Reviewed)).ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(counts, page, (int)total, rows);
    }

    public async Task<StudentAssessmentResult> GetAsync(Guid assessmentId, Guid studentId, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        if (assessmentId == Guid.Empty) throw new TeacherRequestException("Select an assessment.", nameof(assessmentId));
        if (studentId == Guid.Empty) throw new TeacherRequestException("Select an enrolled student.", nameof(studentId));
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        Guid classId = await OwnedClass(context, assessmentId, teacherId, cancellationToken);
        var student = await (from enrollment in context.Enrollments.AsNoTracking()
                             join person in context.Students.AsNoTracking() on enrollment.StudentId equals person.Id
                             where enrollment.ClassSectionId == classId && person.Id == studentId
                             select new { person.Id, person.Name }).SingleOrDefaultAsync(cancellationToken)
            ?? throw new TeacherRequestException("Student is unavailable in this assessment's class.", nameof(studentId));
        var attempt = await context.AssessmentSessions.AsNoTracking()
            .Where(s => s.AssessmentId == assessmentId && s.StudentId == studentId && s.ClassSectionId == classId)
            .Select(s => new { s.Id, s.Status, s.StartedAt, s.SubmittedAt, s.AiSummary, s.AiSuggestedPoints }).SingleOrDefaultAsync(cancellationToken);
        if (attempt is null)
        {
            await transaction.CommitAsync(cancellationToken);
            return new(new(student.Id, student.Name, AttemptStatus.NotAttempted, false), null, null, null, [], [], null, null, null);
        }
        var criteria = await (from c in context.RubricCriteria.AsNoTracking()
                              join score in context.SessionRubricScores.AsNoTracking().Where(s => s.SessionId == attempt.Id && s.AssessmentId == assessmentId)
                                  on c.Id equals score.CriterionId into scores
                              from score in scores.DefaultIfEmpty()
                              where c.AssessmentId == assessmentId
                              orderby c.Position, c.Id
                              select new { c.Id, c.Name, c.MaxPoints, Points = score == null ? (decimal?)null : score.SuggestedPoints,
                                  Evidence = score == null ? null : score.Evidence }).ToListAsync(cancellationToken);
        var rubric = criteria.Select(c => new RubricResult(c.Name, c.MaxPoints, c.Points ?? 0, c.Evidence)
            { CriterionId = c.Id, HasSuggestedPoints = c.Points.HasValue }).ToArray();
        var conversation = await context.TranscriptEntries.AsNoTracking().Where(t => t.SessionId == attempt.Id).OrderBy(t => t.Position)
            .Select(t => new TranscriptTurn(t.Position, t.Speaker, t.Text)).ToListAsync(cancellationToken);
        var review = await context.TeacherReviews.AsNoTracking().Where(r => r.SessionId == attempt.Id)
            .Select(r => new TeacherDecision(r.FinalPoints, r.Feedback, r.ReviewedAt)).SingleOrDefaultAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(new(student.Id, student.Name, attempt.Status, attempt.Status == AttemptStatus.Submitted && review is not null), attempt.Id, attempt.StartedAt, attempt.SubmittedAt,
            rubric, conversation, attempt.AiSummary, attempt.AiSuggestedPoints, review);
    }

    private static async Task<Guid> OwnedClass(TeacherDbContext context, Guid assessmentId, Guid teacherId, CancellationToken ct)
    {
        if (assessmentId == Guid.Empty) throw new TeacherRequestException("Select an assessment.", nameof(assessmentId));
        return await context.OwnedAssessments(teacherId).AsNoTracking().Where(a => a.Id == assessmentId)
            .Select(a => (Guid?)a.ClassSectionId).SingleOrDefaultAsync(ct)
            ?? throw new TeacherRequestException("Assessment is unavailable.", nameof(assessmentId));
    }
}
