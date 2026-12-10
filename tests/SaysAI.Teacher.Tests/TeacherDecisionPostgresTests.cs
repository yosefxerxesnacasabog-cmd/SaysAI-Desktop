using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SaysAI.Teacher.Application;
using SaysAI.Teacher.Data;

namespace SaysAI.Teacher.Tests;

public sealed class TeacherDecisionPostgresTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    [PostgresFact]
    public async Task Criterion_scores_reopen_separately_from_original_AI_scores_and_reject_invalid_edits()
    {
        using var services = database.NewServices();
        var scenario = await BackendWorkflowScenario.CreateAsync(services, database);
        var results = services.GetRequiredService<IAssessmentResults>();
        var original = await results.GetAsync(scenario.Assessment.Id, scenario.Students[7]);
        var scores = new Dictionary<Guid, decimal>
        {
            [original.Rubric[0].CriterionId!.Value] = 8m,
            [original.Rubric[1].CriterionId!.Value] = 4m
        };
        await results.SaveDecisionAsync(scenario.SubmittedSessionId,
            new(12m, "Reviewed") { CriterionScores = scores });
        scores[original.Rubric[1].CriterionId!.Value] = 6m;
        await Assert.ThrowsAsync<TeacherRequestException>(() => results.SaveDecisionAsync(scenario.SubmittedSessionId,
            new(14m, "Invalid") { CriterionScores = scores }));

        using var fresh = database.NewServices();
        fresh.GetRequiredService<TeacherSession>().SignIn(scenario.Teacher);
        var reopened = await fresh.GetRequiredService<IAssessmentResults>().GetAsync(scenario.Assessment.Id, scenario.Students[7]);
        var decision = Assert.IsType<TeacherDecision>(reopened.Decision);
        Assert.Equal(12m, decision.FinalPoints);
        Assert.Equal("Reviewed", decision.Feedback);
        Assert.Equal(8m, decision.CriterionScores![original.Rubric[0].CriterionId!.Value]);
        Assert.Equal(4m, decision.CriterionScores[original.Rubric[1].CriterionId!.Value]);
        Assert.Equal(original.AiSuggestedPoints, reopened.AiSuggestedPoints);
        Assert.Equal(original.Rubric, reopened.Rubric);
    }

    [PostgresFact]
    public async Task Zero_exact_maximum_and_two_decimal_scores_upsert_one_review_and_preserve_all_original_evidence()
    {
        using var services = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(services, database);
        var results = services.GetRequiredService<IAssessmentResults>(); string original = await scenario.EvidenceSnapshotAsync(database);
        TeacherDecision? previous = null;
        foreach (decimal score in new[] { 0m, 15m, 7.25m, 7.25m })
        {
            var decision = await results.SaveDecisionAsync(scenario.SubmittedSessionId, new(score, " Independent teacher feedback. "));
            Assert.Equal(score, decision.FinalPoints); Assert.Equal(" Independent teacher feedback. ", decision.Feedback);
            Assert.Equal(TimeSpan.Zero, decision.ReviewedAt.Offset); Assert.Equal(0, decision.ReviewedAt.UtcTicks % 10);
            if (previous is not null) Assert.True(decision.ReviewedAt > previous.ReviewedAt);
            await using var fresh = database.NewContext();
            var review = Assert.Single(await fresh.TeacherReviews.Where(r => r.SessionId == scenario.SubmittedSessionId).ToArrayAsync());
            Assert.Equal(scenario.Teacher.Id, review.TeacherId);
            Assert.Equal(decision, new TeacherDecision(review.FinalPoints, review.Feedback, review.ReviewedAt));
            previous = decision;
        }
        var read = await results.GetAsync(scenario.Assessment.Id, scenario.Students[7]);
        Assert.Equal(previous, read.Decision); Assert.Equal(AttemptStatus.Submitted, read.Student.Status); Assert.True(read.Student.Reviewed);
        var roster = await results.GetRosterAsync(scenario.Assessment.Id, 1);
        Assert.Equal(new AttemptCounts(4, 3, 4), roster.Counts);
        Assert.Contains(roster.Students, s => s.StudentId == scenario.Students[7] && s.Reviewed && s.Status == AttemptStatus.Submitted);
        Assert.Equal(original, await scenario.EvidenceSnapshotAsync(database));
    }

    [PostgresFact]
    public async Task Submitted_session_without_AI_evaluation_is_eligible_and_missing_AI_remains_unavailable()
    {
        using var services = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(services, database, missingAi: true);
        var results = services.GetRequiredService<IAssessmentResults>(); string original = await scenario.EvidenceSnapshotAsync(database);
        var saved = await results.SaveDecisionAsync(scenario.SubmittedSessionId, new(12.5m, null));
        var read = await results.GetAsync(scenario.Assessment.Id, scenario.Students[7]);
        Assert.Equal(saved, read.Decision); Assert.Null(read.AiSuggestedPoints); Assert.Null(read.AiSummary);
        Assert.All(read.Rubric, r => Assert.Null(r.AvailableSuggestedPoints)); Assert.True(read.Student.Reviewed);
        Assert.Equal(original, await scenario.EvidenceSnapshotAsync(database));
    }

    [PostgresFact]
    public async Task Foreign_nonexistent_and_in_progress_sessions_are_rejected_without_creating_reviews()
    {
        using var owner = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(owner, database);
        using var foreign = database.NewServices(); await BackendWorkflowScenario.CreateAsync(foreign, database);
        var results = owner.GetRequiredService<IAssessmentResults>();
        await Assert.ThrowsAsync<TeacherRequestException>(() => foreign.GetRequiredService<IAssessmentResults>().SaveDecisionAsync(scenario.SubmittedSessionId, new(1, null)));
        await Assert.ThrowsAsync<TeacherRequestException>(() => results.SaveDecisionAsync(Guid.NewGuid(), new(1, null)));
        var partial = await results.GetAsync(scenario.Assessment.Id, scenario.Students[4]);
        await Assert.ThrowsAsync<TeacherRequestException>(() => results.SaveDecisionAsync(partial.SessionId!.Value, new(1, null)));
        var absent = await results.GetAsync(scenario.Assessment.Id, scenario.Students[0]); Assert.Null(absent.SessionId);
        await using var fresh = database.NewContext();
        var sessions = fresh.AssessmentSessions.Where(s => s.AssessmentId == scenario.Assessment.Id).Select(s => s.Id);
        Assert.False(await fresh.TeacherReviews.AnyAsync(r => sessions.Contains(r.SessionId)));
    }

    [PostgresFact]
    public async Task Invalid_score_or_feedback_update_preserves_the_previous_decision_without_rounding()
    {
        using var services = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(services, database);
        var results = services.GetRequiredService<IAssessmentResults>();
        var original = await results.SaveDecisionAsync(scenario.SubmittedSessionId, new(8.25m, "Original teacher feedback"));
        var invalid = new (SaveTeacherDecision Request, string Field)[]
        {
            (new(-1, null), "FinalPoints"), (new(15.01m, null), "FinalPoints"), (new(1.001m, null), "FinalPoints"),
            (new(100_000_000m, null), "FinalPoints"), (new(decimal.MaxValue, null), "FinalPoints"),
            (new(1, "bad\0text"), "Feedback"), (new(1, "bad\ud800text"), "Feedback")
        };
        foreach (var (request, field) in invalid)
        {
            Assert.Equal(field, (await Assert.ThrowsAsync<TeacherRequestException>(() => results.SaveDecisionAsync(scenario.SubmittedSessionId, request))).Field);
            await using var fresh = database.NewContext();
            var review = await fresh.TeacherReviews.SingleAsync(r => r.SessionId == scenario.SubmittedSessionId);
            Assert.Equal(original, new TeacherDecision(review.FinalPoints, review.Feedback, review.ReviewedAt));
        }
    }

    [PostgresFact]
    public async Task Optional_feedback_preserves_null_empty_whitespace_unicode_and_long_text_exactly()
    {
        using var services = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(services, database);
        string?[] inputs = [null, "", "  \n ", "  Clear explanation 🌱\n", new string('x', 10_000)];
        foreach (var feedback in inputs)
        {
            var decision = await services.GetRequiredService<IAssessmentResults>().SaveDecisionAsync(scenario.SubmittedSessionId, new(7.5m, feedback));
            Assert.Equal(feedback, decision.Feedback);
            await using var fresh = database.NewContext();
            Assert.Equal(feedback, (await fresh.TeacherReviews.SingleAsync(r => r.SessionId == scenario.SubmittedSessionId)).Feedback);
        }
    }

    [PostgresFact]
    public async Task Missing_rubric_configuration_rejects_an_update_without_overwriting_the_review()
    {
        using var services = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(services, database);
        var results = services.GetRequiredService<IAssessmentResults>(); var original = await results.SaveDecisionAsync(scenario.SubmittedSessionId, new(5, null));
        await using (var setup = database.NewContext()) await setup.RubricCriteria.Where(c => c.AssessmentId == scenario.Assessment.Id).ExecuteDeleteAsync();
        Assert.Equal("Criteria", (await Assert.ThrowsAsync<TeacherRequestException>(() => results.SaveDecisionAsync(scenario.SubmittedSessionId, new(5, "Rejected")))).Field);
        await using var fresh = database.NewContext(); var review = await fresh.TeacherReviews.SingleAsync(r => r.SessionId == scenario.SubmittedSessionId);
        Assert.Equal(original, new TeacherDecision(review.FinalPoints, review.Feedback, review.ReviewedAt));
    }

    [PostgresFact]
    public async Task Individually_valid_but_excessive_aggregate_rubric_is_rejected()
    {
        using var services = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(services, database);
        await using (var setup = database.NewContext()) await setup.RubricCriteria.Where(c => c.AssessmentId == scenario.Assessment.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.MaxPoints, AssessmentLimits.MaximumStoredPoints));
        Assert.Equal("Criteria", (await Assert.ThrowsAsync<TeacherRequestException>(() => services.GetRequiredService<IAssessmentResults>()
            .SaveDecisionAsync(scenario.SubmittedSessionId, new(1, null)))).Field);
        await using var fresh = database.NewContext(); Assert.False(await fresh.TeacherReviews.AnyAsync(r => r.SessionId == scenario.SubmittedSessionId));
    }

    [PostgresFact]
    public async Task Submitted_integrity_requires_saved_answers_and_actual_student_answer_evidence()
    {
        using var services = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(services, database);
        var results = services.GetRequiredService<IAssessmentResults>();
        await using (var setup = database.NewContext()) await setup.AssessmentSessions.Where(s => s.Id == scenario.SubmittedSessionId)
            .ExecuteUpdateAsync(set => set.SetProperty(s => s.HasSavedAnswers, false));
        await Assert.ThrowsAsync<TeacherRequestException>(() => results.SaveDecisionAsync(scenario.SubmittedSessionId, new(1, null)));
        await using (var setup = database.NewContext())
        {
            await setup.AssessmentSessions.Where(s => s.Id == scenario.SubmittedSessionId).ExecuteUpdateAsync(set => set.SetProperty(s => s.HasSavedAnswers, true));
            await setup.TranscriptEntries.Where(t => t.SessionId == scenario.SubmittedSessionId && t.Speaker == TranscriptSpeaker.Student).ExecuteDeleteAsync();
        }
        await Assert.ThrowsAsync<TeacherRequestException>(() => results.SaveDecisionAsync(scenario.SubmittedSessionId, new(1, null)));
        await using var fresh = database.NewContext(); Assert.False(await fresh.TeacherReviews.AnyAsync(r => r.SessionId == scenario.SubmittedSessionId));
    }

    [PostgresFact]
    public async Task Failed_new_review_commit_rolls_back_without_modifying_evidence()
    {
        var failure = new CommitFailure(); using var services = database.NewServices(failure); var scenario = await BackendWorkflowScenario.CreateAsync(services, database);
        string original = await scenario.EvidenceSnapshotAsync(database); failure.Armed = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => services.GetRequiredService<IAssessmentResults>().SaveDecisionAsync(scenario.SubmittedSessionId, new(8, "Should roll back")));
        await using var fresh = database.NewContext(); Assert.False(await fresh.TeacherReviews.AnyAsync(r => r.SessionId == scenario.SubmittedSessionId));
        Assert.Equal(original, await scenario.EvidenceSnapshotAsync(database));
    }

    [PostgresFact]
    public async Task Failed_review_update_commit_preserves_the_original_decision_and_evidence()
    {
        var failure = new CommitFailure(); using var services = database.NewServices(failure); var scenario = await BackendWorkflowScenario.CreateAsync(services, database);
        var results = services.GetRequiredService<IAssessmentResults>(); var original = await results.SaveDecisionAsync(scenario.SubmittedSessionId, new(5, "Original"));
        string evidence = await scenario.EvidenceSnapshotAsync(database); failure.Armed = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => results.SaveDecisionAsync(scenario.SubmittedSessionId, new(10, "Should roll back")));
        await using var fresh = database.NewContext(); var review = await fresh.TeacherReviews.SingleAsync(r => r.SessionId == scenario.SubmittedSessionId);
        Assert.Equal(original, new TeacherDecision(review.FinalPoints, review.Feedback, review.ReviewedAt));
        Assert.Equal(evidence, await scenario.EvidenceSnapshotAsync(database));
    }

    [PostgresFact]
    public async Task Grading_waits_for_the_shared_assessment_lock_and_rechecks_a_deleted_session_after_lookup()
    {
        var commands = new LockCommands(); using var services = database.NewServices(commands); var scenario = await BackendWorkflowScenario.CreateAsync(services, database);
        await using var holder = database.NewContext(); await using var transaction = await holder.Database.BeginTransactionAsync();
        await holder.LockOwnedAssessmentAsync(scenario.Assessment.Id, scenario.Teacher.Id);
        commands.Attempted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var grading = services.GetRequiredService<IAssessmentResults>().SaveDecisionAsync(scenario.SubmittedSessionId, new(5, null), timeout.Token);
        try
        {
            await commands.Attempted.Task.WaitAsync(timeout.Token); Assert.False(grading.IsCompleted);
            await holder.AssessmentSessions.Where(s => s.Id == scenario.SubmittedSessionId).ExecuteDeleteAsync();
            await transaction.CommitAsync();
            await Assert.ThrowsAsync<TeacherRequestException>(() => grading);
        }
        finally { timeout.Cancel(); }
        await using var fresh = database.NewContext();
        Assert.False(await fresh.TeacherReviews.AnyAsync(r => r.SessionId == scenario.SubmittedSessionId));
        Assert.True(await fresh.Assessments.AnyAsync(a => a.Id == scenario.Assessment.Id));
        Assert.Equal(11, await fresh.Enrollments.CountAsync(e => e.ClassSectionId == scenario.ClassId));
    }

    [PostgresFact]
    public async Task Concurrent_explicit_saves_serialize_into_one_coherent_review_record()
    {
        using var first = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(first, database);
        using var second = database.NewServices(); second.GetRequiredService<TeacherSession>().SignIn(scenario.Teacher);
        string original = await scenario.EvidenceSnapshotAsync(database);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<TeacherDecision> Save(ServiceProvider scope, decimal points, string feedback)
        { await start.Task; return await scope.GetRequiredService<IAssessmentResults>().SaveDecisionAsync(scenario.SubmittedSessionId, new(points, feedback), timeout.Token); }
        var a = Save(first, 6, "First explicit decision"); var b = Save(second, 9, "Second explicit decision"); start.SetResult();
        var decisions = await Task.WhenAll(a, b).WaitAsync(timeout.Token);
        Assert.NotEqual(decisions[0].ReviewedAt, decisions[1].ReviewedAt);
        await using var fresh = database.NewContext(); var review = Assert.Single(await fresh.TeacherReviews.Where(r => r.SessionId == scenario.SubmittedSessionId).ToArrayAsync());
        Assert.Equal(decisions.OrderBy(d => d.ReviewedAt).Last(), new TeacherDecision(review.FinalPoints, review.Feedback, review.ReviewedAt));
        Assert.Equal(original, await scenario.EvidenceSnapshotAsync(database));
    }

    [PostgresFact]
    public async Task Review_timestamp_advances_monotonically_and_invalidates_existing_delete_preview()
    {
        using var services = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(services, database);
        var results = services.GetRequiredService<IAssessmentResults>(); await results.SaveDecisionAsync(scenario.SubmittedSessionId, new(5, null));
        var future = EvidenceIntakeRules.NormalizeTimestamp(DateTimeOffset.UtcNow.AddDays(1));
        await using (var setup = database.NewContext()) await setup.TeacherReviews.Where(r => r.SessionId == scenario.SubmittedSessionId)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.ReviewedAt, future));
        var deletion = services.GetRequiredService<IAssessmentDeletion>(); var old = await deletion.PreviewAsync(scenario.Assessment.Id);
        var updated = await results.SaveDecisionAsync(scenario.SubmittedSessionId, new(6, "Updated teacher decision"));
        Assert.Equal(future.AddTicks(10), updated.ReviewedAt);
        var refreshed = Assert.IsType<AssessmentDeletePreview>(await deletion.ConfirmAsync(old));
        Assert.NotEqual(old.ImpactToken, refreshed.ImpactToken); Assert.Equal(old.AnsweredStudentCount, refreshed.AnsweredStudentCount);
        await using var fresh = database.NewContext(); Assert.True(await fresh.Assessments.AnyAsync(a => a.Id == scenario.Assessment.Id));
    }

    private sealed class CommitFailure : DbTransactionInterceptor
    {
        internal bool Armed;
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default) => Armed ? throw new InvalidOperationException("Injected teacher review commit failure.") : ValueTask.FromResult(result);
    }

    internal sealed class LockCommands : DbCommandInterceptor
    {
        internal TaskCompletionSource? Attempted;
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("FOR UPDATE OF assessment")) Attempted?.TrySetResult();
            return ValueTask.FromResult(result);
        }
    }
}
