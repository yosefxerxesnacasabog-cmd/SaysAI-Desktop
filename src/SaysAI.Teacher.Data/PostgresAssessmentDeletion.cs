using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Data;

internal sealed class PostgresAssessmentDeletion(
    IDbContextFactory<TeacherDbContext> database, TeacherSession session) : IAssessmentDeletion
{
    public async Task<AssessmentDeletePreview> PreviewAsync(Guid assessmentId, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.LockOwnedAssessmentAsync(assessmentId, teacherId, cancellationToken);
        var preview = await ReadImpactAsync(context, assessmentId, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return preview;
    }

    public async Task<AssessmentDeletePreview?> ConfirmAsync(
        AssessmentDeletePreview preview, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.LockOwnedAssessmentAsync(preview.AssessmentId, teacherId, cancellationToken);
        var current = await ReadImpactAsync(context, preview.AssessmentId, cancellationToken);
        if (preview != current)
            return current;

        await context.OwnedAssessments(teacherId).Where(x => x.Id == preview.AssessmentId)
            .ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return null;
    }

    private static async Task<AssessmentDeletePreview> ReadImpactAsync(
        TeacherDbContext context, Guid assessmentId, CancellationToken cancellationToken)
    {
        var sessions = await context.AssessmentSessions.Where(x => x.AssessmentId == assessmentId)
            .OrderBy(x => x.Id)
            .Select(x => new SessionImpact(x.Id, x.StudentId, x.HasSavedAnswers, x.Status,
                context.TranscriptEntries.Count(turn => turn.SessionId == x.Id),
                context.TeacherReviews.Where(review => review.SessionId == x.Id)
                    .Select(review => (DateTimeOffset?)review.ReviewedAt).FirstOrDefault()))
            .ToListAsync(cancellationToken);
        string token = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(sessions)));
        return new AssessmentDeletePreview(assessmentId, sessions.Count(x => x.Answered), token);
    }

    private sealed record SessionImpact(
        Guid Id, Guid StudentId, bool Answered, AttemptStatus Status, int TranscriptTurns, DateTimeOffset? ReviewedAt);
}
