using System.Data;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Data;

internal sealed class PostgresAssessmentResults(IDbContextFactory<TeacherDbContext> database, TeacherSession session) : IAssessmentResults, IAssessmentRosterQueries
{
    public async Task<TeacherDecision> SaveDecisionAsync(Guid sessionId, SaveTeacherDecision request, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        cancellationToken.ThrowIfCancellationRequested();
        if (sessionId == Guid.Empty) throw new TeacherRequestException("Select a submitted session.", nameof(sessionId));
        if (request is null) throw new TeacherRequestException("Supply a teacher decision.", nameof(request));
        if (!AssessmentLimits.IsStoredPoints(request.FinalPoints))
            throw new TeacherRequestException("Enter nonnegative final points up to 99,999,999.99 with at most two decimal places.", "FinalPoints");
        if (request.Feedback is { } feedback)
        {
            if (feedback.Contains('\0')) throw new TeacherRequestException("Feedback must not contain NUL characters.", "Feedback");
            try { _ = new UTF8Encoding(false, true).GetByteCount(feedback); }
            catch (EncoderFallbackException) { throw new TeacherRequestException("Feedback must contain valid Unicode.", "Feedback"); }
        }
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        // This ownership-scoped lookup finds only a candidate; all authorization/state is rechecked under the lock.
        Guid assessmentId = await context.AssessmentSessions.AsNoTracking().Where(s => s.Id == sessionId &&
            context.OwnedAssessments(teacherId).Any(a => a.Id == s.AssessmentId && a.ClassSectionId == s.ClassSectionId))
            .Select(s => (Guid?)s.AssessmentId).SingleOrDefaultAsync(cancellationToken)
            ?? throw new TeacherRequestException("Submitted session is unavailable.", nameof(sessionId));
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.LockOwnedAssessmentAsync(assessmentId, teacherId, cancellationToken);
        var attempt = await context.AssessmentSessions.AsNoTracking().Where(s => s.Id == sessionId && s.AssessmentId == assessmentId &&
            context.OwnedAssessments(teacherId).Any(a => a.Id == s.AssessmentId && a.ClassSectionId == s.ClassSectionId) &&
            context.Enrollments.Any(e => e.StudentId == s.StudentId && e.ClassSectionId == s.ClassSectionId))
            .Select(s => new { s.Status, s.HasSavedAnswers, s.StartedAt, s.SubmittedAt }).SingleOrDefaultAsync(cancellationToken)
            ?? throw new TeacherRequestException("Submitted session is unavailable.", nameof(sessionId));
        if (attempt.Status != AttemptStatus.Submitted || !attempt.HasSavedAnswers || attempt.StartedAt == default ||
            attempt.SubmittedAt is null || attempt.SubmittedAt < attempt.StartedAt)
            throw new TeacherRequestException("Only an intact submitted session can receive a teacher decision.", nameof(sessionId));
        var studentAnswers = await context.TranscriptEntries.AsNoTracking().Where(t => t.SessionId == sessionId && t.Speaker == TranscriptSpeaker.Student)
            .Select(t => t.Text).ToListAsync(cancellationToken);
        if (!studentAnswers.Any(text => !string.IsNullOrWhiteSpace(text)))
            throw new TeacherRequestException("Submitted session has no saved Student answer evidence.", nameof(sessionId));
        var maxima = await context.RubricCriteria.AsNoTracking().Where(c => c.AssessmentId == assessmentId)
            .ToDictionaryAsync(c => c.Id, c => c.MaxPoints, cancellationToken);
        decimal maximum = 0;
        if (maxima.Count == 0) throw new TeacherRequestException("Assessment rubric is missing.", "Criteria");
        foreach (decimal points in maxima.Values)
        {
            if (points <= 0 || !AssessmentLimits.IsStoredPoints(points) || points > AssessmentLimits.MaximumStoredPoints - maximum)
                throw new TeacherRequestException("Assessment rubric maximum is invalid or exceeds the stored score range.", "Criteria");
            maximum += points;
        }
        if (request.FinalPoints > maximum)
            throw new TeacherRequestException("Final points must not exceed the assessment rubric total.", "FinalPoints");
        var review = await context.TeacherReviews.SingleOrDefaultAsync(r => r.SessionId == sessionId, cancellationToken);
        if (review is not null && review.TeacherId != teacherId)
            throw new TeacherRequestException("Existing teacher decision is unavailable.", nameof(sessionId));
        string? scoresJson = review?.CriterionScoresJson;
        if (request.CriterionScores is { } scores)
        {
            var validatedScores = new Dictionary<Guid, decimal>(scores);
            if (validatedScores.Count != maxima.Count || validatedScores.Any(score =>
                    !maxima.TryGetValue(score.Key, out decimal limit) ||
                    !AssessmentLimits.IsStoredPoints(score.Value) || score.Value > limit))
                throw new TeacherRequestException("Enter a valid score within the maximum for each rubric criterion.", "CriterionScores");
            if (validatedScores.Values.Sum() != request.FinalPoints)
                throw new TeacherRequestException("The total must equal the sum of the rubric scores.", "FinalPoints");
            scoresJson = JsonSerializer.Serialize(validatedScores);
        }
        else if (scoresJson is not null && review!.FinalPoints != request.FinalPoints)
        {
            throw new TeacherRequestException("Update the rubric scores to change the total.", "CriterionScores");
        }
        DateTimeOffset reviewedAt = EvidenceIntakeRules.NormalizeTimestamp(DateTimeOffset.UtcNow);
        if (review is not null && reviewedAt <= review.ReviewedAt)
        {
            // Keep the existing deletion token meaningful even for clock rollback or rapid explicit re-saves.
            if (review.ReviewedAt.UtcTicks > DateTimeOffset.MaxValue.UtcTicks - 10)
                throw new TeacherRequestException("Stored review timestamp cannot be advanced.", nameof(sessionId));
            reviewedAt = EvidenceIntakeRules.NormalizeTimestamp(review.ReviewedAt).AddTicks(10);
        }
        if (review is null)
        {
            review = new TeacherReview { SessionId = sessionId, TeacherId = teacherId };
            context.TeacherReviews.Add(review);
        }
        review.FinalPoints = request.FinalPoints;
        review.CriterionScoresJson = scoresJson;
        review.Feedback = request.Feedback; // Optional text is preserved exactly, including whitespace and empty string.
        review.ReviewedAt = reviewedAt;
        await context.SaveChangesAsync(cancellationToken);
        await context.Entry(review).ReloadAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return ToDecision(review);
    }

    public async Task<AssessmentRosterPage> GetRosterAsync(Guid assessmentId, int page, CancellationToken cancellationToken = default)
        => await GetRosterAsync(assessmentId, new AssessmentRosterQuery(Page: page), cancellationToken);

    public async Task<AssessmentRosterPage> GetRosterAsync(Guid assessmentId, AssessmentRosterQuery query, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        cancellationToken.ThrowIfCancellationRequested();
        if (assessmentId == Guid.Empty) throw new TeacherRequestException("Select an assessment.", nameof(assessmentId));
        if (query is null) throw new TeacherRequestException("Supply a roster query.", nameof(query));
        int page = query.Page;
        if (page < 1) throw new TeacherRequestException("Page numbers start at 1.", nameof(page));
        if (!Enum.IsDefined(query.Sort)) throw new TeacherRequestException("Select a supported roster order.", "Sort");
        if (query.Status is { } suppliedStatus && !Enum.IsDefined(suppliedStatus))
            throw new TeacherRequestException("Select a supported participation status.", "Status");
        string? pattern = DataRules.LiteralContainsPattern(query.Search);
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
        var filtered = roster;
        if (pattern is not null) filtered = filtered.Where(s => EF.Functions.ILike(s.Name, pattern, "\\"));
        if (query.Status is { } status) filtered = filtered.Where(s => s.Status == status);
        int filteredTotal = pattern is null && query.Status is null ? (int)total : await filtered.CountAsync(cancellationToken);
        var ordered = query.Sort switch
        {
            RosterSort.NameDescending => filtered.OrderByDescending(s => s.Name).ThenBy(s => s.Id),
            RosterSort.StatusAscending => filtered.OrderBy(s => s.Status == AttemptStatus.NotAttempted ? 0 : s.Status == AttemptStatus.InProgress ? 1 : 2)
                .ThenBy(s => s.Name).ThenBy(s => s.Id),
            RosterSort.StatusDescending => filtered.OrderByDescending(s => s.Status == AttemptStatus.NotAttempted ? 0 : s.Status == AttemptStatus.InProgress ? 1 : 2)
                .ThenBy(s => s.Name).ThenBy(s => s.Id),
            _ => filtered.OrderBy(s => s.Name).ThenBy(s => s.Id)
        };
        long offset = (long)(page - 1) * AssessmentRosterPage.PageSize;
        var rows = offset >= filteredTotal ? [] : await ordered
            .Skip((int)offset).Take(AssessmentRosterPage.PageSize)
            .Select(s => new StudentAssessmentRow(s.Id, s.Name, s.Status, s.Reviewed)).ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(counts, page, (int)total, rows) { FilteredTotalStudents = filteredTotal };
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
            .SingleOrDefaultAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(new(student.Id, student.Name, attempt.Status, attempt.Status == AttemptStatus.Submitted && review is not null), attempt.Id, attempt.StartedAt, attempt.SubmittedAt,
            rubric, conversation, attempt.AiSummary, attempt.AiSuggestedPoints, review is null ? null : ToDecision(review));
    }

    private static TeacherDecision ToDecision(TeacherReview review) =>
        new(review.FinalPoints, review.Feedback, review.ReviewedAt)
        {
            CriterionScores = review.CriterionScoresJson is { } json
                ? JsonSerializer.Deserialize<Dictionary<Guid, decimal>>(json)
                : null
        };

    private static async Task<Guid> OwnedClass(TeacherDbContext context, Guid assessmentId, Guid teacherId, CancellationToken ct)
    {
        if (assessmentId == Guid.Empty) throw new TeacherRequestException("Select an assessment.", nameof(assessmentId));
        return await context.OwnedAssessments(teacherId).AsNoTracking().Where(a => a.Id == assessmentId)
            .Select(a => (Guid?)a.ClassSectionId).SingleOrDefaultAsync(ct)
            ?? throw new TeacherRequestException("Assessment is unavailable.", nameof(assessmentId));
    }
}
