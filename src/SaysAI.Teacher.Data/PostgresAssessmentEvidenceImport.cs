using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Data;

internal sealed class PostgresAssessmentEvidenceImport(IDbContextFactory<TeacherDbContext> database, TeacherSession session)
    : IAssessmentEvidenceImport
{
    public async Task<EvidenceImportOutcome> ImportAsync(Guid assessmentId, EvidencePackage package, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        cancellationToken.ThrowIfCancellationRequested();
        if (assessmentId == Guid.Empty) throw new TeacherRequestException("Select an assessment.", nameof(assessmentId));
        var errors = EvidenceIntakeRules.Validate(package).ToList();
        if (errors.Count != 0) return Rejected(errors);
        // Freeze collections and normalize before any await or equality comparison.
        package = EvidenceIntakeRules.Snapshot(package);
        errors.AddRange(EvidencePackageValidator.Validate(package));
        if (errors.Count != 0) return Rejected(errors);
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        // READ COMMITTED is intentional: reads after waiting for identity locks must see the winner's commit.
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await context.LockOwnedAssessmentAsync(assessmentId, teacherId, cancellationToken);
            var assessment = await context.OwnedAssessments(teacherId).AsNoTracking().SingleAsync(a => a.Id == assessmentId, cancellationToken);
            if (package.AssessmentId != assessmentId) errors.Add(new("$.assessmentId", "reference", "Package does not match the selected assessment."));
            if (package.ClassSectionId != assessment.ClassSectionId) errors.Add(new("$.classSectionId", "reference", "Package does not match the selected assessment's class."));
            if (errors.Count != 0) return Rejected(errors);

            // Sort the actual signed 64-bit lock keys, including both identity namespaces, to handle hash collisions safely.
            var keys = package.Students.Select(s => LockKey("student:", s.ExternalStudentId))
                .Concat(package.Students.Where(s => s.Session is not null).Select(s => LockKey("session:", s.Session!.ExternalSessionId)))
                .Distinct().Order().ToArray();
            foreach (long key in keys)
                await context.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock({key})", cancellationToken);

            var criteria = await context.RubricCriteria.AsNoTracking().Where(c => c.AssessmentId == assessmentId).ToDictionaryAsync(c => c.Id, cancellationToken);
            decimal rubricTotal = 0;
            foreach (var criterion in criteria.Values)
            {
                if (criterion.MaxPoints <= 0 || !AssessmentLimits.IsStoredPoints(criterion.MaxPoints) || criterion.MaxPoints > AssessmentLimits.MaximumStoredPoints - rubricTotal)
                { errors.Add(new("$", "rubric", "Assessment rubric maximum is not representable; correct the assessment configuration.")); break; }
                rubricTotal += criterion.MaxPoints;
            }
            if (criteria.Count == 0) errors.Add(new("$", "rubric", "The selected assessment has no rubric criteria."));
            if (errors.Count != 0) return Rejected(errors);
            string[] externalStudents = package.Students.Select(s => s.ExternalStudentId).ToArray();
            string[] externalSessions = package.Students.Where(s => s.Session is not null).Select(s => s.Session!.ExternalSessionId).ToArray();
            var students = await context.Students.Where(s => externalStudents.Contains(s.ExternalId))
                .ToDictionaryAsync(s => s.ExternalId, StringComparer.Ordinal, cancellationToken);
            Guid[] studentIds = students.Values.Select(s => s.Id).ToArray();
            var enrolled = (await context.Enrollments.AsNoTracking().Where(e => e.ClassSectionId == assessment.ClassSectionId && studentIds.Contains(e.StudentId))
                .Select(e => e.StudentId).ToListAsync(cancellationToken)).ToHashSet();
            var sessions = await context.AssessmentSessions.Where(s =>
                (s.AssessmentId == assessmentId && studentIds.Contains(s.StudentId)) || externalSessions.Contains(s.ExternalId!)).ToListAsync(cancellationToken);
            var byExternalSession = sessions.Where(s => s.ExternalId is not null).ToDictionary(s => s.ExternalId!, StringComparer.Ordinal);
            var byStudent = sessions.Where(s => s.AssessmentId == assessmentId).ToDictionary(s => s.StudentId);
            Guid[] sessionIds = byStudent.Values.Select(s => s.Id).ToArray();
            var turns = (await context.TranscriptEntries.Where(t => sessionIds.Contains(t.SessionId)).ToListAsync(cancellationToken)).ToLookup(t => t.SessionId);
            var scores = (await context.SessionRubricScores.Where(s => sessionIds.Contains(s.SessionId)).ToListAsync(cancellationToken)).ToLookup(s => s.SessionId);
            int created = 0, updated = 0, unchanged = 0;
            for (int i = 0; i < package.Students.Count; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var input = package.Students[i];
                string path = $"$.students[{i}]";
                if (!students.TryGetValue(input.ExternalStudentId, out var student))
                {
                    student = new Student { Id = Guid.NewGuid(), ExternalId = input.ExternalStudentId, Name = input.DisplayName };
                    students.Add(input.ExternalStudentId, student);
                    context.Students.Add(student);
                }
                else if (!string.Equals(student.Name, input.DisplayName, StringComparison.Ordinal))
                    errors.Add(new(path + ".displayName", "identity", "External student identity has a conflicting display name."));
                if (enrolled.Add(student.Id)) context.Enrollments.Add(new() { ClassSectionId = assessment.ClassSectionId, StudentId = student.Id });
                if (input.Session is not { } incoming) continue; // Preserve any existing attempt.
                path += ".session";
                decimal total = 0;
                foreach (var score in incoming.RubricScores)
                {
                    string scorePath = path + $".rubricScores[criterionId={score.CriterionId}]";
                    if (!criteria.TryGetValue(score.CriterionId, out var criterion))
                        errors.Add(new(scorePath + ".criterionId", "reference", "Criterion does not belong to the selected assessment."));
                    else if (score.SuggestedPoints > criterion.MaxPoints)
                        errors.Add(new(scorePath + ".suggestedPoints", "points", "Suggested points exceed the criterion maximum."));
                    if (score.SuggestedPoints > AssessmentLimits.MaximumStoredPoints - total)
                        errors.Add(new(path + ".rubricScores", "points", "Combined suggested points exceed the stored total limit."));
                    else total += score.SuggestedPoints;
                }
                if (incoming.AiSuggestedPoints is { } suggested && (suggested != total || suggested > rubricTotal))
                    errors.Add(new(path + ".aiSuggestedPoints", "points", "Suggested total must equal supplied rubric scores and fit the assessment maximum."));
                byStudent.TryGetValue(student.Id, out var existing);
                if (byExternalSession.TryGetValue(incoming.ExternalSessionId, out var external) &&
                    (external.AssessmentId != assessmentId || external.StudentId != student.Id || external.Id != existing?.Id))
                {
                    errors.Add(new(path + ".externalSessionId", "identity", "External session identity is already associated with another attempt."));
                    continue;
                }
                if (existing is null)
                {
                    existing = new AssessmentSession { Id = Guid.NewGuid(), AssessmentId = assessmentId, ClassSectionId = assessment.ClassSectionId,
                        StudentId = student.Id, ExternalId = incoming.ExternalSessionId };
                    context.AssessmentSessions.Add(existing);
                    Apply(existing, incoming);
                    foreach (var turn in incoming.Conversation) context.TranscriptEntries.Add(NewTurn(existing.Id, turn));
                    foreach (var score in incoming.RubricScores) context.SessionRubricScores.Add(NewScore(existing.Id, assessmentId, score));
                    created++;
                    continue;
                }
                var previous = new EvidenceSession(existing.ExternalId!, existing.Status, existing.HasSavedAnswers, existing.StartedAt, existing.SubmittedAt,
                    turns[existing.Id].Select(t => new EvidenceTurn(t.Position, t.Speaker, t.Text)).ToArray(),
                    scores[existing.Id].Select(s => new EvidenceRubricScore(s.CriterionId, s.SuggestedPoints, s.Evidence)).ToArray(), existing.AiSummary, existing.AiSuggestedPoints);
                var change = EvidenceIntakeRules.Compare(previous, incoming);
                if (change == EvidenceSessionChange.Conflict)
                {
                    errors.Add(new(path, "conflict", "Session conflicts with saved evidence; retain the original identity, start and all existing evidence. Submitted evidence is immutable."));
                    continue;
                }
                if (change == EvidenceSessionChange.Unchanged) { unchanged++; continue; }
                Apply(existing, incoming);
                var oldPositions = turns[existing.Id].Select(t => t.Position).ToHashSet();
                foreach (var turn in incoming.Conversation.Where(t => !oldPositions.Contains(t.Position)))
                    context.TranscriptEntries.Add(NewTurn(existing.Id, turn));
                var oldScores = scores[existing.Id].ToDictionary(s => s.CriterionId);
                foreach (var score in incoming.RubricScores)
                {
                    if (!oldScores.TryGetValue(score.CriterionId, out var oldScore)) context.SessionRubricScores.Add(NewScore(existing.Id, assessmentId, score));
                    else if (oldScore.Evidence is null && score.Evidence is not null) oldScore.Evidence = score.Evidence;
                }
                updated++;
            }
            if (errors.Count != 0) return Rejected(errors); // No SaveChanges on any validation failure.
            bool changed = context.ChangeTracker.HasChanges();
            if (changed) await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new(changed ? EvidenceImportStatus.Imported : EvidenceImportStatus.Unchanged, created, updated, unchanged, []);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // A non-cooperating writer may race the protocol. Roll back the aborted transaction before returning.
            await transaction.RollbackAsync(CancellationToken.None);
            return Rejected([new("$", "uniqueConflict:23505", "Concurrent unique identity conflict. Recheck identities and retry the entire package.")]);
        }
    }

    private static long LockKey(string domain, string identity) => BinaryPrimitives.ReadInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(domain + identity)));
    private static EvidenceImportOutcome Rejected(IReadOnlyList<EvidenceValidationError> errors) => new(EvidenceImportStatus.Rejected, 0, 0, 0, errors);
    private static TranscriptEntry NewTurn(Guid sessionId, EvidenceTurn t) => new() { SessionId = sessionId, Position = t.Position, Speaker = t.Speaker, Text = t.Text };
    private static SessionRubricScore NewScore(Guid sessionId, Guid assessmentId, EvidenceRubricScore s) => new()
    { SessionId = sessionId, AssessmentId = assessmentId, CriterionId = s.CriterionId, SuggestedPoints = s.SuggestedPoints, Evidence = s.Evidence };
    private static void Apply(AssessmentSession target, EvidenceSession source)
    {
        target.Status = source.Status; target.HasSavedAnswers = source.HasSavedAnswers;
        target.StartedAt = source.StartedAt; target.SubmittedAt = source.SubmittedAt;
        target.AiSummary = source.AiSummary; target.AiSuggestedPoints = source.AiSuggestedPoints;
    }
}
