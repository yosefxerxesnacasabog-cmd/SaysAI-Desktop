using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SaysAI.Teacher.Application;
using SaysAI.Teacher.Data;

namespace SaysAI.Teacher.Tests;

public sealed class BackendWorkflowTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    [PostgresFact]
    public async Task Public_teacher_workflow_creates_reuses_imports_reads_grades_and_reimports_without_corrupting_evidence()
    {
        using var services = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(services, database);
        var details = await services.GetRequiredService<IAssessmentDetails>().GetAsync(scenario.Assessment.Id);
        Assert.Equal(scenario.Rubric.Criteria, details.Criteria.Select(c => new RubricCriterionInput(c.Name, c.Description, c.MaxPoints)).ToArray());
        Assert.All(details.Criteria, c => Assert.NotEqual(Guid.Empty, c.Id));
        var results = services.GetRequiredService<IAssessmentResults>();
        var first = await results.GetRosterAsync(scenario.Assessment.Id, 1); var second = await results.GetRosterAsync(scenario.Assessment.Id, 2);
        Assert.Equal(new AttemptCounts(4, 3, 4), first.Counts); Assert.Equal(first.Counts, second.Counts);
        Assert.Equal(11, first.TotalStudents); Assert.Equal(10, first.Students.Count); Assert.Single(second.Students);
        Assert.Equal(11, first.Students.Concat(second.Students).Select(s => s.StudentId).Distinct().Count());
        var absent = await results.GetAsync(scenario.Assessment.Id, scenario.Students[0]);
        Assert.Equal(AttemptStatus.NotAttempted, absent.Student.Status); Assert.Null(absent.SessionId); Assert.Null(absent.Decision); Assert.Empty(absent.Conversation);
        var partial = await results.GetAsync(scenario.Assessment.Id, scenario.Students[4]);
        Assert.Equal(AttemptStatus.InProgress, partial.Student.Status); Assert.NotEmpty(partial.Conversation); Assert.Null(partial.AiSuggestedPoints);
        Assert.All(partial.Rubric, r => Assert.Null(r.AvailableSuggestedPoints));
        var submitted = await results.GetAsync(scenario.Assessment.Id, scenario.Students[7]);
        Assert.Equal(AttemptStatus.Submitted, submitted.Student.Status); Assert.NotEmpty(submitted.Conversation); Assert.NotNull(submitted.AiSuggestedPoints);
        string evidence = await scenario.EvidenceSnapshotAsync(database);
        var decision = await results.SaveDecisionAsync(submitted.SessionId!.Value, new(8.75m, "Independent teacher assessment."));
        using var reopened = database.NewServices();
        Assert.Equal(scenario.Teacher, await reopened.GetRequiredService<ITeacherAccounts>().SignInAsync(scenario.Teacher.Gmail, "a strong test password"));
        var freshResults = reopened.GetRequiredService<IAssessmentResults>();
        var reviewed = await freshResults.GetAsync(scenario.Assessment.Id, scenario.Students[7]);
        Assert.Equal(decision, reviewed.Decision); Assert.True(reviewed.Student.Reviewed); Assert.Equal(AttemptStatus.Submitted, reviewed.Student.Status);
        Assert.Equal(submitted.AiSummary, reviewed.AiSummary); Assert.Equal(submitted.AiSuggestedPoints, reviewed.AiSuggestedPoints);
        Assert.Equal(submitted.Conversation, reviewed.Conversation); Assert.Equal(submitted.Rubric, reviewed.Rubric);
        Assert.Equal(first.Counts, (await freshResults.GetRosterAsync(scenario.Assessment.Id, 1)).Counts);
        var importer = reopened.GetRequiredService<IAssessmentEvidenceImport>();
        Assert.Equal(EvidenceImportStatus.Unchanged, (await importer.ImportAsync(scenario.Assessment.Id, scenario.Package)).Status);
        var conflict = scenario.Package.Students.ToArray(); conflict[7] = conflict[7] with { Session = conflict[7].Session! with { AiSummary = "Conflicting submitted evidence" } };
        Assert.Equal(EvidenceImportStatus.Rejected, (await importer.ImportAsync(scenario.Assessment.Id, scenario.Package with { Students = conflict })).Status);
        Assert.Equal(decision, (await freshResults.GetAsync(scenario.Assessment.Id, scenario.Students[7])).Decision);
        Assert.Equal(evidence, await scenario.EvidenceSnapshotAsync(database));
        await using var context = database.NewContext();
        Guid[] sessions = await context.AssessmentSessions.Where(s => s.AssessmentId == scenario.Assessment.Id).Select(s => s.Id).ToArrayAsync();
        Assert.Equal(7, sessions.Length); Assert.Equal(14, await context.TranscriptEntries.CountAsync(t => sessions.Contains(t.SessionId)));
        Assert.Equal(12, await context.SessionRubricScores.CountAsync(s => s.AssessmentId == scenario.Assessment.Id));
        Assert.Equal(11, await context.Enrollments.CountAsync(e => e.ClassSectionId == scenario.ClassId));
        Assert.Equal(1, await context.TeacherReviews.CountAsync(r => sessions.Contains(r.SessionId)));
    }

    [PostgresFact]
    public async Task Abandoned_then_confirmed_deletion_preserves_other_assessment_library_students_and_enrollments()
    {
        using var services = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(services, database);
        await services.GetRequiredService<IAssessmentResults>().SaveDecisionAsync(scenario.SubmittedSessionId, new(9, "Teacher feedback"));
        var other = await services.GetRequiredService<IAssessments>().CreateAsync(scenario.ClassId, new("Unrelated", "Preserve this assessment.",
            DateTimeOffset.UtcNow, [], [new("A separate question")], []) { ReusableRubricId = scenario.Rubric.Id });
        var deletion = services.GetRequiredService<IAssessmentDeletion>(); var preview = await deletion.PreviewAsync(scenario.Assessment.Id);
        Assert.Equal(7, preview.AnsweredStudentCount);
        // Abandoning a preview invokes no confirmation operation and must not delete anything.
        Assert.Equal(scenario.Assessment.Id, (await services.GetRequiredService<IAssessmentDetails>().GetAsync(scenario.Assessment.Id)).Assessment.Id);
        await using (var before = database.NewContext()) Assert.True(await before.TeacherReviews.AnyAsync(r => r.SessionId == scenario.SubmittedSessionId));
        Guid[] sessionIds;
        await using (var before = database.NewContext()) sessionIds = await before.AssessmentSessions.Where(s => s.AssessmentId == scenario.Assessment.Id).Select(s => s.Id).ToArrayAsync();
        Assert.Null(await deletion.ConfirmAsync(preview));
        await using var fresh = database.NewContext();
        Assert.False(await fresh.Assessments.AnyAsync(a => a.Id == scenario.Assessment.Id));
        Assert.False(await fresh.AssessmentQuestions.AnyAsync(q => q.AssessmentId == scenario.Assessment.Id));
        Assert.False(await fresh.RubricCriteria.AnyAsync(c => c.AssessmentId == scenario.Assessment.Id));
        Assert.False(await fresh.LearningMaterials.AnyAsync(m => m.AssessmentId == scenario.Assessment.Id));
        Assert.False(await fresh.AssessmentSessions.AnyAsync(s => s.AssessmentId == scenario.Assessment.Id));
        Assert.False(await fresh.TranscriptEntries.AnyAsync(t => sessionIds.Contains(t.SessionId)));
        Assert.False(await fresh.SessionRubricScores.AnyAsync(s => s.AssessmentId == scenario.Assessment.Id));
        Assert.False(await fresh.TeacherReviews.AnyAsync(r => sessionIds.Contains(r.SessionId)));
        Assert.True(await fresh.Assessments.AnyAsync(a => a.Id == other.Id));
        Assert.Equal(2, await fresh.RubricCriteria.CountAsync(c => c.AssessmentId == other.Id));
        Assert.True(await fresh.ReusableRubrics.AnyAsync(r => r.Id == scenario.Rubric.Id));
        Assert.Equal(11, await fresh.Students.CountAsync(s => scenario.Students.Values.Contains(s.Id)));
        Assert.Equal(11, await fresh.Enrollments.CountAsync(e => e.ClassSectionId == scenario.ClassId));
        var library = await services.GetRequiredService<IReusableRubrics>().GetAsync(scenario.Rubric.Id);
        Assert.Equal(scenario.Rubric.Criteria, library.Criteria);
    }

    [PostgresFact]
    public async Task Grading_serializes_with_duplicate_import_and_preserves_both_decision_and_AI_evidence()
    {
        var gate = new CommitGate(); using var gradingServices = database.NewServices(gate);
        var scenario = await BackendWorkflowScenario.CreateAsync(gradingServices, database);
        var commands = new TeacherDecisionPostgresTests.LockCommands(); using var importingServices = database.NewServices(commands);
        importingServices.GetRequiredService<TeacherSession>().SignIn(scenario.Teacher);
        string original = await scenario.EvidenceSnapshotAsync(database);
        commands.Attempted = new(TaskCreationOptions.RunContinuationsAsynchronously); gate.Armed = true;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var grading = gradingServices.GetRequiredService<IAssessmentResults>().SaveDecisionAsync(scenario.SubmittedSessionId, new(8, "Teacher decision"), timeout.Token);
        TeacherDecision decision;
        try
        {
            await gate.Entered.Task.WaitAsync(timeout.Token);
            var importing = importingServices.GetRequiredService<IAssessmentEvidenceImport>().ImportAsync(scenario.Assessment.Id, scenario.Package, timeout.Token);
            await commands.Attempted.Task.WaitAsync(timeout.Token); Assert.False(importing.IsCompleted);
            gate.Release.TrySetResult(); decision = await grading;
            Assert.Equal(EvidenceImportStatus.Unchanged, (await importing).Status);
        }
        finally { gate.Release.TrySetResult(); timeout.Cancel(); }
        Assert.Equal(original, await scenario.EvidenceSnapshotAsync(database));
        Assert.Equal(decision, (await importingServices.GetRequiredService<IAssessmentResults>().GetAsync(scenario.Assessment.Id, scenario.Students[7])).Decision);
    }

    [PostgresFact]
    public async Task Grading_first_forces_a_concurrent_stale_delete_confirmation_to_request_reconfirmation()
    {
        var gate = new CommitGate(); using var gradingServices = database.NewServices(gate);
        var scenario = await BackendWorkflowScenario.CreateAsync(gradingServices, database);
        var commands = new TeacherDecisionPostgresTests.LockCommands(); using var deletingServices = database.NewServices(commands);
        deletingServices.GetRequiredService<TeacherSession>().SignIn(scenario.Teacher);
        var deletion = deletingServices.GetRequiredService<IAssessmentDeletion>(); var preview = await deletion.PreviewAsync(scenario.Assessment.Id);
        commands.Attempted = new(TaskCreationOptions.RunContinuationsAsynchronously); gate.Armed = true;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var grading = gradingServices.GetRequiredService<IAssessmentResults>().SaveDecisionAsync(scenario.SubmittedSessionId, new(8, "New review"), timeout.Token);
        AssessmentDeletePreview refreshed;
        try
        {
            await gate.Entered.Task.WaitAsync(timeout.Token);
            var deleting = deletion.ConfirmAsync(preview, timeout.Token);
            await commands.Attempted.Task.WaitAsync(timeout.Token); Assert.False(deleting.IsCompleted);
            gate.Release.TrySetResult(); await grading;
            refreshed = Assert.IsType<AssessmentDeletePreview>(await deleting);
        }
        finally { gate.Release.TrySetResult(); timeout.Cancel(); }
        Assert.NotEqual(preview.ImpactToken, refreshed.ImpactToken); Assert.Equal(preview.AnsweredStudentCount, refreshed.AnsweredStudentCount);
        await using (var fresh = database.NewContext()) Assert.True(await fresh.TeacherReviews.AnyAsync(r => r.SessionId == scenario.SubmittedSessionId));
        Assert.Null(await deletion.ConfirmAsync(refreshed));
        await using var check = database.NewContext(); Assert.False(await check.TeacherReviews.AnyAsync(r => r.SessionId == scenario.SubmittedSessionId));
    }

    [PostgresFact]
    public async Task Deletion_first_rejects_grading_after_its_preliminary_session_lookup()
    {
        var gate = new CommitGate(); using var deletingServices = database.NewServices(gate);
        var scenario = await BackendWorkflowScenario.CreateAsync(deletingServices, database);
        var deletion = deletingServices.GetRequiredService<IAssessmentDeletion>(); var preview = await deletion.PreviewAsync(scenario.Assessment.Id);
        var commands = new TeacherDecisionPostgresTests.LockCommands(); using var gradingServices = database.NewServices(commands);
        gradingServices.GetRequiredService<TeacherSession>().SignIn(scenario.Teacher);
        commands.Attempted = new(TaskCreationOptions.RunContinuationsAsynchronously); gate.Armed = true;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var deleting = deletion.ConfirmAsync(preview, timeout.Token);
        try
        {
            await gate.Entered.Task.WaitAsync(timeout.Token);
            var grading = gradingServices.GetRequiredService<IAssessmentResults>().SaveDecisionAsync(scenario.SubmittedSessionId, new(8, null), timeout.Token);
            await commands.Attempted.Task.WaitAsync(timeout.Token); Assert.False(grading.IsCompleted);
            gate.Release.TrySetResult(); Assert.Null(await deleting);
            await Assert.ThrowsAsync<TeacherRequestException>(() => grading);
        }
        finally { gate.Release.TrySetResult(); timeout.Cancel(); }
        await using var fresh = database.NewContext();
        Assert.False(await fresh.Assessments.AnyAsync(a => a.Id == scenario.Assessment.Id));
        Assert.False(await fresh.TeacherReviews.AnyAsync(r => r.SessionId == scenario.SubmittedSessionId));
        Assert.Equal(11, await fresh.Enrollments.CountAsync(e => e.ClassSectionId == scenario.ClassId));
    }

    [PostgresFact]
    public async Task Cancellation_at_commit_rolls_back_the_uncommitted_teacher_decision()
    {
        var gate = new CommitGate(); using var services = database.NewServices(gate);
        var scenario = await BackendWorkflowScenario.CreateAsync(services, database); string original = await scenario.EvidenceSnapshotAsync(database);
        gate.Armed = true; using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var grading = services.GetRequiredService<IAssessmentResults>().SaveDecisionAsync(scenario.SubmittedSessionId, new(8, "Cancelled decision"), timeout.Token);
        try
        {
            await gate.Entered.Task.WaitAsync(timeout.Token); timeout.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => grading);
        }
        finally { gate.Release.TrySetResult(); timeout.Cancel(); }
        await using var fresh = database.NewContext(); Assert.False(await fresh.TeacherReviews.AnyAsync(r => r.SessionId == scenario.SubmittedSessionId));
        Assert.Equal(original, await scenario.EvidenceSnapshotAsync(database));
    }

    private sealed class CommitGate : DbTransactionInterceptor
    {
        internal bool Armed;
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (Armed) { Entered.TrySetResult(); await Release.Task.WaitAsync(cancellationToken); }
            return result;
        }
    }
}
