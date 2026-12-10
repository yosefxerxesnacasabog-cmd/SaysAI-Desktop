using System.Collections.Concurrent;
using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SaysAI.EvidenceFixtures;
using SaysAI.Teacher.Application;
using SaysAI.Teacher.Data;

namespace SaysAI.Teacher.Tests;

public sealed class EvidencePostgresTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private sealed record Scenario(TeacherIdentity Teacher, Guid ClassId, AssessmentSummary Assessment, EvidencePackage Package);
    private static async Task<Scenario> NewScenario(ServiceProvider services)
    {
        string unique = Guid.NewGuid().ToString("N");
        var teacher = await services.GetRequiredService<ITeacherAccounts>().RegisterAsync(new(
            $"fictional{unique}@gmail.com", unique, "Fictional", null, "Teacher", "a strong test password", "a strong test password"));
        services.GetRequiredService<TeacherSession>().SignIn(teacher);
        var section = await services.GetRequiredService<IClassSections>().CreateAsync(new("Fictional stage 3", "Science", "10"));
        var assessment = await services.GetRequiredService<IAssessments>().CreateAsync(section.Id, AssessmentTestInputs.Valid() with
            { Criteria = [new("Understanding", "Explains the concept", 10), new("Clarity", "Organizes the answer", 5)] });
        var details = await services.GetRequiredService<IAssessmentDetails>().GetAsync(assessment.Id);
        var package = EvidenceFixtureFactory.Bind(section.Id, assessment.Id, details.Criteria[0].Id, details.Criteria[1].Id);
        // Isolate test identities while retaining the exact fictional eleven-student evidence template.
        package = package with { Students = package.Students.Select((s, i) => s with { ExternalStudentId = $"stage3-{unique}-{i:00}" }).ToArray() };
        return new(teacher, section.Id, assessment, package);
    }
    private static EvidencePackage Change(EvidencePackage package, int index, Func<EvidenceStudent, EvidenceStudent> change)
    {
        var students = package.Students.ToArray(); students[index] = change(students[index]); return package with { Students = students };
    }
    private static EvidencePackage SessionChange(EvidencePackage package, int index, Func<EvidenceSession, EvidenceSession> change) =>
        Change(package, index, s => s with { Session = change(s.Session!) });
    private static Task<EvidenceImportOutcome> Import(ServiceProvider services, EvidencePackage package, CancellationToken ct = default) =>
        services.GetRequiredService<IAssessmentEvidenceImport>().ImportAsync(package.AssessmentId, package, ct);

    [PostgresFact]
    public async Task Eleven_student_import_persists_exact_evidence_and_semantic_duplicates_do_not_write()
    {
        var commands = new Commands(); using var services = database.NewServices(commands); var scenario = await NewScenario(services);
        var imported = await Import(services, scenario.Package);
        Assert.Equal(EvidenceImportStatus.Imported, imported.Status); Assert.Equal(7, imported.CreatedSessions); Assert.Empty(imported.Errors);
        await using (var fresh = database.NewContext())
        {
            var enrollments = await fresh.Enrollments.Where(e => e.ClassSectionId == scenario.ClassId).ToArrayAsync();
            Assert.Equal(11, enrollments.Length);
            var ids = enrollments.Select(e => e.StudentId).ToArray();
            Assert.Equal(11, await fresh.Students.CountAsync(s => ids.Contains(s.Id)));
            var sessions = await fresh.AssessmentSessions.Where(s => s.AssessmentId == scenario.Assessment.Id).ToArrayAsync();
            Assert.Equal(7, sessions.Length); Assert.Equal(3, sessions.Count(s => s.Status == AttemptStatus.InProgress));
            Assert.Equal(4, sessions.Count(s => s.Status == AttemptStatus.Submitted));
            var sessionIds = sessions.Select(s => s.Id).ToArray();
            Assert.Equal(14, await fresh.TranscriptEntries.CountAsync(t => sessionIds.Contains(t.SessionId)));
            Assert.Equal(12, await fresh.SessionRubricScores.CountAsync(s => s.AssessmentId == scenario.Assessment.Id));
            foreach (var source in scenario.Package.Students.Where(s => s.Session is not null))
            {
                var stored = Assert.Single(sessions, s => s.ExternalId == source.Session!.ExternalSessionId);
                Assert.Equal(source.Session!.AiSummary, stored.AiSummary); Assert.Equal(source.Session.AiSuggestedPoints, stored.AiSuggestedPoints);
                Assert.Equal(source.Session.Conversation.Select(t => t.Text), await fresh.TranscriptEntries.Where(t => t.SessionId == stored.Id).OrderBy(t => t.Position).Select(t => t.Text).ToArrayAsync());
            }
        }
        string before = await Snapshot(scenario);
        string json = EvidencePackageParser.Serialize(scenario.Package);
        var fields = JsonSerializer.Deserialize<JsonElement>(json).EnumerateObject().Reverse().ToDictionary(p => p.Name, p => p.Value);
        var formatted = JsonSerializer.Serialize(fields, new JsonSerializerOptions { WriteIndented = true });
        var parsed = EvidencePackageParser.Parse(formatted).Package!;
        var reordered = parsed with
        { Students = parsed.Students.Reverse().Select(s => s with { Session = s.Session is null ? null : s.Session with
            { Conversation = s.Session.Conversation.Reverse().ToArray(), RubricScores = s.Session.RubricScores.Reverse().ToArray() } }).ToArray() };
        commands.Sql.Clear();
        var repeated = await Import(services, reordered);
        Assert.Equal(EvidenceImportStatus.Unchanged, repeated.Status); Assert.Equal(7, repeated.UnchangedSessions);
        Assert.Equal(0, repeated.CreatedSessions); Assert.Equal(0, repeated.UpdatedSessions);
        Assert.All(commands.Sql, sql => Assert.False(sql.TrimStart().StartsWith("INSERT", StringComparison.OrdinalIgnoreCase) ||
            sql.TrimStart().StartsWith("UPDATE", StringComparison.OrdinalIgnoreCase) || sql.TrimStart().StartsWith("DELETE", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(before, await Snapshot(scenario));
    }

    [PostgresFact]
    public async Task Seven_fractional_digits_and_equivalent_offsets_round_trip_without_false_conflicts()
    {
        using var services = database.NewServices(); var scenario = await NewScenario(services);
        var package = SessionChange(scenario.Package, 7, s => s with
            { StartedAt = s.StartedAt.AddTicks(1234567), SubmittedAt = s.SubmittedAt!.Value.AddTicks(7654321) });
        Assert.Equal(EvidenceImportStatus.Imported, (await Import(services, package)).Status);
        string before = await Snapshot(scenario);
        var offsets = SessionChange(package, 7, s => s with { StartedAt = s.StartedAt.ToOffset(TimeSpan.FromHours(8)), SubmittedAt = s.SubmittedAt!.Value.ToOffset(TimeSpan.FromHours(-5)) });
        Assert.Equal(EvidenceImportStatus.Unchanged, (await Import(services, offsets)).Status);
        await using var fresh = database.NewContext();
        var session = await fresh.AssessmentSessions.SingleAsync(s => s.ExternalId == package.Students[7].Session!.ExternalSessionId);
        Assert.Equal(0, session.StartedAt.UtcTicks % 10); Assert.Equal(0, session.SubmittedAt!.Value.UtcTicks % 10);
        Assert.Equal(EvidenceIntakeRules.NormalizeTimestamp(package.Students[7].Session!.StartedAt), session.StartedAt);
        Assert.Equal(before, await Snapshot(scenario));
    }

    [PostgresFact]
    public async Task Forward_updates_submission_null_sessions_and_omissions_preserve_saved_evidence()
    {
        using var services = database.NewServices(); var scenario = await NewScenario(services); await Import(services, scenario.Package);
        var forward = SessionChange(scenario.Package, 4, s => s with { Conversation = [..s.Conversation, new(3, TranscriptSpeaker.Student, "Additional answer.")] });
        var outcome = await Import(services, forward); Assert.Equal(1, outcome.UpdatedSessions);
        var submitted = SessionChange(forward, 5, s => s with { Status = AttemptStatus.Submitted, SubmittedAt = s.StartedAt.AddMinutes(2), AiSummary = "Completed", AiSuggestedPoints = 5 });
        Assert.Equal(1, (await Import(services, submitted)).UpdatedSessions);
        string before = await Snapshot(scenario);
        var nulls = submitted with { Students = [submitted.Students[4] with { Session = null }] };
        Assert.Equal(EvidenceImportStatus.Unchanged, (await Import(services, nulls)).Status);
        Assert.Equal(before, await Snapshot(scenario));
        await using var fresh = database.NewContext();
        var completed = await fresh.AssessmentSessions.SingleAsync(s => s.ExternalId == submitted.Students[5].Session!.ExternalSessionId);
        Assert.Equal(AttemptStatus.Submitted, completed.Status); Assert.Equal(5m, completed.AiSuggestedPoints);
    }

    [PostgresFact]
    public async Task Missing_score_evidence_can_be_completed_but_existing_evidence_cannot_be_replaced()
    {
        using var services = database.NewServices(); var scenario = await NewScenario(services);
        var package = SessionChange(scenario.Package, 5, s => s with { RubricScores = s.RubricScores.Select(r => r with { Evidence = null }).ToArray() });
        await Import(services, package);
        var filled = SessionChange(package, 5, s => s with { RubricScores = s.RubricScores.Select(r => r with { Evidence = "New available evidence" }).ToArray() });
        Assert.Equal(1, (await Import(services, filled)).UpdatedSessions);
        string before = await Snapshot(scenario);
        var changed = SessionChange(filled, 5, s => s with { RubricScores = s.RubricScores.Select(r => r with { Evidence = "Replacement" }).ToArray() });
        Assert.Equal(EvidenceImportStatus.Rejected, (await Import(services, changed)).Status);
        Assert.Equal(before, await Snapshot(scenario));
    }

    [PostgresFact]
    public async Task Foreign_assessment_criterion_and_global_session_references_are_rejected()
    {
        using var services = database.NewServices(); var scenario = await NewScenario(services); await Import(services, scenario.Package);
        var other = await services.GetRequiredService<IAssessments>().CreateAsync(scenario.ClassId, AssessmentTestInputs.Valid());
        var details = await services.GetRequiredService<IAssessmentDetails>().GetAsync(other.Id);
        var foreign = SessionChange(scenario.Package, 7, s => s with { RubricScores = [s.RubricScores[0] with { CriterionId = details.Criteria[0].Id }, s.RubricScores[1]] });
        var rejected = await Import(services, foreign);
        Assert.Equal(EvidenceImportStatus.Rejected, rejected.Status); Assert.Contains(rejected.Errors, e => e.Path.Contains("criterionId"));
        var collision = EvidenceFixtureFactory.Bind(scenario.ClassId, other.Id, details.Criteria[0].Id, details.Criteria[1].Id);
        collision = collision with { Students = [scenario.Package.Students[7]] };
        rejected = await Import(services, collision);
        Assert.Equal(EvidenceImportStatus.Rejected, rejected.Status); Assert.Contains(rejected.Errors, e => e.Path.EndsWith("externalSessionId"));
        await using var fresh = database.NewContext(); Assert.False(await fresh.AssessmentSessions.AnyAsync(s => s.AssessmentId == other.Id));
    }

    [PostgresFact]
    public async Task External_student_identity_comparison_is_ordinal_case_sensitive_without_name_overwrite()
    {
        using var services = database.NewServices(); var scenario = await NewScenario(services);
        string external = "case-" + Guid.NewGuid().ToString("N");
        var package = scenario.Package with { Students = [new(external, "Fictional Lower", null), new(external.ToUpperInvariant(), "Fictional Upper", null)] };
        Assert.Equal(EvidenceImportStatus.Imported, (await Import(services, package)).Status);
        await using var fresh = database.NewContext();
        Assert.Equal(2, await fresh.Students.CountAsync(s => s.ExternalId == external || s.ExternalId == external.ToUpperInvariant()));
        Assert.Equal(2, await fresh.Enrollments.CountAsync(e => e.ClassSectionId == scenario.ClassId));
    }

    // Keep every database scenario individually discoverable even when PostgreSQL is unavailable.
    [PostgresFact] public Task Atomic_rejection_of_conflicting_student_name() => AssertAtomicRejection("student-name");
    [PostgresFact] public Task Atomic_rejection_of_wrong_class() => AssertAtomicRejection("class");
    [PostgresFact] public Task Atomic_rejection_of_wrong_assessment() => AssertAtomicRejection("assessment");
    [PostgresFact] public Task Atomic_rejection_of_unknown_criterion() => AssertAtomicRejection("criterion");
    [PostgresFact] public Task Atomic_rejection_of_above_maximum_score() => AssertAtomicRejection("score-bound");
    [PostgresFact] public Task Atomic_rejection_of_inconsistent_suggested_total() => AssertAtomicRejection("suggested-total");
    [PostgresFact] public Task Atomic_rejection_of_submitted_without_answers() => AssertAtomicRejection("submitted-no-answer");
    [PostgresFact] public Task Atomic_rejection_of_conflicting_submitted_evidence() => AssertAtomicRejection("submitted-conflict");
    [PostgresFact] public Task Atomic_rejection_of_replaced_session_identity() => AssertAtomicRejection("session-replacement");
    [PostgresFact] public Task Atomic_rejection_of_globally_conflicting_session() => AssertAtomicRejection("global-session");
    [PostgresFact] public Task Atomic_rejection_of_status_regression() => AssertAtomicRejection("regression");
    [PostgresFact] public Task Atomic_rejection_of_destructive_progress() => AssertAtomicRejection("destructive-progress");
    [PostgresFact] public Task Atomic_rejection_of_incompatible_postgres_text() => AssertAtomicRejection("nul");

    private async Task AssertAtomicRejection(string fault)
    {
        using var services = database.NewServices(); var scenario = await NewScenario(services); await Import(services, scenario.Package);
        var package = scenario.Package;
        package = fault switch
        {
            "student-name" => Change(package, 7, s => s with { DisplayName = "Conflicting identity" }),
            "class" => package with { ClassSectionId = Guid.NewGuid() },
            "assessment" => package with { AssessmentId = Guid.NewGuid() },
            "criterion" => SessionChange(package, 7, s => s with { RubricScores = [s.RubricScores[0] with { CriterionId = Guid.NewGuid() }, s.RubricScores[1]] }),
            "score-bound" => SessionChange(package, 7, s => s with { RubricScores = [s.RubricScores[0] with { SuggestedPoints = 11 }, s.RubricScores[1]], AiSuggestedPoints = 13 }),
            "suggested-total" => SessionChange(package, 7, s => s with { AiSuggestedPoints = 0 }),
            "submitted-no-answer" => SessionChange(package, 7, s => s with { Conversation = [], HasSavedAnswers = false }),
            "submitted-conflict" => SessionChange(package, 7, s => s with { AiSummary = "Conflicting summary" }),
            "session-replacement" => SessionChange(package, 7, s => s with { ExternalSessionId = "replacement-" + Guid.NewGuid().ToString("N") }),
            "global-session" => SessionChange(package with { Students = [package.Students[7]] }, 0, s => s with { ExternalSessionId = scenario.Package.Students[8].Session!.ExternalSessionId }),
            "regression" => SessionChange(package, 7, s => s with { Status = AttemptStatus.InProgress, SubmittedAt = null }),
            "destructive-progress" => SessionChange(package, 5, s => s with { RubricScores = [] }),
            _ => Change(package, 7, s => s with { DisplayName = "bad\0name" })
        };
        string newIdentity = "atomic-" + Guid.NewGuid().ToString("N");
        package = package with { Students = [new(newIdentity, "New Fictional Student", null), ..package.Students] };
        string before = await Snapshot(scenario);
        var outcome = await services.GetRequiredService<IAssessmentEvidenceImport>().ImportAsync(scenario.Assessment.Id, package);
        Assert.Equal(EvidenceImportStatus.Rejected, outcome.Status); Assert.NotEmpty(outcome.Errors);
        Assert.Equal(0, outcome.CreatedSessions); Assert.Equal(0, outcome.UpdatedSessions);
        Assert.Equal(before, await Snapshot(scenario));
        await using var check = database.NewContext(); Assert.False(await check.Students.AnyAsync(s => s.ExternalId == newIdentity));
    }

    [PostgresFact]
    public async Task Read_only_results_distinguish_not_attempted_partial_zero_and_missing_AI_and_preserve_reviews()
    {
        using var services = database.NewServices(); var scenario = await NewScenario(services);
        var package = SessionChange(scenario.Package, 4, s => s with { RubricScores = [new(scenario.Package.Students[7].Session!.RubricScores[0].CriterionId, 0, null)] });
        package = SessionChange(package, 8, s => s with { RubricScores = [], AiSummary = null, AiSuggestedPoints = null });
        await Import(services, package);
        var ids = await StudentIds(scenario); var reads = services.GetRequiredService<IAssessmentResultReads>();
        var absent = await reads.GetAsync(scenario.Assessment.Id, ids[0]);
        Assert.Equal(AttemptStatus.NotAttempted, absent.Student.Status); Assert.Null(absent.SessionId); Assert.Null(absent.StartedAt);
        Assert.Null(absent.SubmittedAt); Assert.Empty(absent.Rubric); Assert.Empty(absent.Conversation); Assert.Null(absent.AiSummary);
        Assert.Null(absent.AiSuggestedPoints); Assert.Null(absent.Decision);
        var partial = await reads.GetAsync(scenario.Assessment.Id, ids[4]);
        Assert.Equal(AttemptStatus.InProgress, partial.Student.Status); Assert.Null(partial.SubmittedAt); Assert.Null(partial.AiSuggestedPoints);
        Assert.Equal(0m, partial.Rubric[0].AvailableSuggestedPoints); Assert.Null(partial.Rubric[1].AvailableSuggestedPoints);
        Assert.True(partial.Rubric[0].HasSuggestedPoints); Assert.False(partial.Rubric[1].HasSuggestedPoints);
        var unavailable = await reads.GetAsync(scenario.Assessment.Id, ids[8]);
        Assert.Equal(AttemptStatus.Submitted, unavailable.Student.Status); Assert.Null(unavailable.AiSummary); Assert.Null(unavailable.AiSuggestedPoints);
        Assert.All(unavailable.Rubric, r => Assert.Null(r.AvailableSuggestedPoints));
        var complete = await reads.GetAsync(scenario.Assessment.Id, ids[7]);
        await using (var setup = database.NewContext())
        {
            setup.TeacherReviews.Add(new() { SessionId = complete.SessionId!.Value, TeacherId = scenario.Teacher.Id, FinalPoints = 8,
                Feedback = "Independent teacher feedback", ReviewedAt = new(2026, 12, 2, 0, 0, 0, TimeSpan.Zero) });
            await setup.SaveChangesAsync();
        }
        string before = await Snapshot(scenario);
        complete = await reads.GetAsync(scenario.Assessment.Id, ids[7]);
        Assert.Equal(AttemptStatus.Submitted, complete.Student.Status); Assert.True(complete.Student.Reviewed);
        Assert.Equal(8m, complete.Decision!.FinalPoints); Assert.Equal("Independent teacher feedback", complete.Decision.Feedback);
        Assert.Equal(new[] { "Understanding", "Clarity" }, complete.Rubric.Select(r => r.Criterion));
        Assert.Equal(new[] { 1, 2 }, complete.Conversation.Select(t => t.Position));
        Assert.Equal(package.Students[7].Session!.AiSuggestedPoints, complete.AiSuggestedPoints);
        Assert.Equal(EvidenceImportStatus.Unchanged, (await Import(services, package)).Status);
        Assert.Equal(EvidenceImportStatus.Rejected, (await Import(services, SessionChange(package, 7, s => s with { AiSummary = "Conflict" }))).Status);
        Assert.Equal(before, await Snapshot(scenario));
    }

    [PostgresFact]
    public async Task Roster_counts_cover_all_enrollments_across_pages_and_review_does_not_change_participation()
    {
        using var services = database.NewServices(); var scenario = await NewScenario(services); await Import(services, scenario.Package);
        var ids = await StudentIds(scenario);
        await using (var setup = database.NewContext())
        {
            var s = await setup.AssessmentSessions.SingleAsync(s => s.AssessmentId == scenario.Assessment.Id && s.StudentId == ids[7]);
            setup.TeacherReviews.Add(new() { SessionId = s.Id, TeacherId = scenario.Teacher.Id, FinalPoints = 5, ReviewedAt = DateTimeOffset.UtcNow });
            await setup.SaveChangesAsync();
        }
        var reads = services.GetRequiredService<IAssessmentResultReads>();
        var first = await reads.GetRosterAsync(scenario.Assessment.Id, 1); var second = await reads.GetRosterAsync(scenario.Assessment.Id, 2);
        Assert.Equal(new AttemptCounts(4, 3, 4), first.Counts); Assert.Equal(first.Counts, second.Counts);
        Assert.Equal(11, first.TotalStudents); Assert.Equal(10, first.Students.Count); Assert.Single(second.Students);
        Assert.Empty(first.Students.Select(s => s.StudentId).Intersect(second.Students.Select(s => s.StudentId)));
        Assert.Contains(first.Students.Concat(second.Students), s => s.StudentId == ids[7] && s.Reviewed && s.Status == AttemptStatus.Submitted);
        Assert.Equal(first.Students, (await reads.GetRosterAsync(scenario.Assessment.Id, 1)).Students);
        Assert.Empty((await reads.GetRosterAsync(scenario.Assessment.Id, 3)).Students);
        Assert.Empty((await reads.GetRosterAsync(scenario.Assessment.Id, int.MaxValue)).Students);
        await Assert.ThrowsAsync<TeacherRequestException>(() => reads.GetRosterAsync(scenario.Assessment.Id, -1));
    }

    [PostgresFact]
    public async Task Preexisting_enrollments_duplicate_names_empty_rosters_and_other_assessment_evidence_are_scoped()
    {
        using var services = database.NewServices(); var scenario = await NewScenario(services);
        var reads = services.GetRequiredService<IAssessmentResultReads>();
        var empty = await reads.GetRosterAsync(scenario.Assessment.Id, 1);
        Assert.Equal(new AttemptCounts(0, 0, 0), empty.Counts); Assert.Empty(empty.Students); Assert.Equal(0, empty.TotalStudents);
        Guid[] ids = [Guid.NewGuid(), Guid.NewGuid()];
        await using (var setup = database.NewContext())
        {
            foreach (var id in ids)
            {
                setup.Students.Add(new() { Id = id, ExternalId = "preexisting-" + id.ToString("N"), Name = "Same Fictional Name" });
                setup.Enrollments.Add(new() { ClassSectionId = scenario.ClassId, StudentId = id });
            }
            await setup.SaveChangesAsync();
        }
        var preexisting = await reads.GetRosterAsync(scenario.Assessment.Id, 1);
        Assert.Equal(new AttemptCounts(2, 0, 0), preexisting.Counts); Assert.Equal(ids.Order(), preexisting.Students.Select(s => s.StudentId));
        Assert.All(preexisting.Students, s => Assert.Equal(AttemptStatus.NotAttempted, s.Status));
        var other = await services.GetRequiredService<IAssessments>().CreateAsync(scenario.ClassId, AssessmentTestInputs.Valid());
        await Import(services, scenario.Package);
        var untouched = await reads.GetRosterAsync(other.Id, 1);
        Assert.Equal(new AttemptCounts(13, 0, 0), untouched.Counts);
        var noAttempt = await reads.GetAsync(other.Id, (await StudentIds(scenario))[7]); Assert.Null(noAttempt.SessionId);
    }

    [PostgresFact]
    public async Task Import_and_reads_reject_cross_teacher_missing_assessment_and_unenrolled_student()
    {
        using var first = database.NewServices(); var own = await NewScenario(first); await Import(first, own.Package);
        using var other = database.NewServices(); var foreign = await NewScenario(other); await Import(other, foreign.Package);
        var reads = other.GetRequiredService<IAssessmentResultReads>(); var studentId = (await StudentIds(own))[0];
        await Assert.ThrowsAsync<TeacherRequestException>(() => Import(other, own.Package));
        foreach (var id in new[] { own.Assessment.Id, Guid.NewGuid() })
        {
            await Assert.ThrowsAsync<TeacherRequestException>(() => reads.GetRosterAsync(id, 1));
            await Assert.ThrowsAsync<TeacherRequestException>(() => reads.GetAsync(id, studentId));
        }
        await Assert.ThrowsAsync<TeacherRequestException>(() => reads.GetAsync(foreign.Assessment.Id, studentId));
        await Assert.ThrowsAsync<TeacherRequestException>(() => reads.GetAsync(foreign.Assessment.Id, Guid.NewGuid()));
        await Assert.ThrowsAsync<TeacherRequestException>(() => other.GetRequiredService<IAssessmentEvidenceImport>().ImportAsync(Guid.NewGuid(), foreign.Package));
    }

    [PostgresFact]
    public async Task Failed_commit_and_cancellation_leave_no_partial_evidence_or_identity_records()
    {
        var failure = new Failure(); using var services = database.NewServices(failure); var scenario = await NewScenario(services);
        string before = await Snapshot(scenario); failure.Armed = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Import(services, scenario.Package));
        Assert.Equal(before, await Snapshot(scenario));
        await using (var fresh = database.NewContext())
        {
            var ids = scenario.Package.Students.Select(s => s.ExternalStudentId).ToArray();
            Assert.False(await fresh.Students.AnyAsync(s => ids.Contains(s.ExternalId)));
        }
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Import(services, scenario.Package, new CancellationToken(true)));
        Assert.Equal(before, await Snapshot(scenario));
        failure.Armed = false; Assert.Equal(EvidenceImportStatus.Imported, (await Import(services, scenario.Package)).Status);
    }

    [PostgresFact]
    public async Task Concurrent_identical_imports_commit_one_copy_and_preserve_ids()
    {
        using var first = database.NewServices(); var scenario = await NewScenario(first);
        using var second = database.NewServices(); second.GetRequiredService<TeacherSession>().SignIn(scenario.Teacher);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<EvidenceImportOutcome> Run(ServiceProvider scope) { await start.Task; return await Import(scope, scenario.Package, timeout.Token); }
        var a = Run(first); var b = Run(second); start.SetResult();
        var results = await Task.WhenAll(a, b).WaitAsync(timeout.Token);
        Assert.Single(results, r => r.Status == EvidenceImportStatus.Imported); Assert.Single(results, r => r.Status == EvidenceImportStatus.Unchanged);
        Assert.Equal(7, results.Sum(r => r.CreatedSessions));
        Assert.Equal(11, (await StudentIds(scenario)).Count);
        await using (var fresh = database.NewContext())
        {
            var ids = await fresh.AssessmentSessions.Where(s => s.AssessmentId == scenario.Assessment.Id).Select(s => s.Id).ToArrayAsync();
            Assert.Equal(7, ids.Length); Assert.Equal(14, await fresh.TranscriptEntries.CountAsync(t => ids.Contains(t.SessionId)));
            Assert.Equal(12, await fresh.SessionRubricScores.CountAsync(s => s.AssessmentId == scenario.Assessment.Id));
        }
        string before = await Snapshot(scenario);
        Assert.Equal(EvidenceImportStatus.Unchanged, (await Import(first, scenario.Package)).Status);
        Assert.Equal(before, await Snapshot(scenario));
    }

    [PostgresFact]
    public async Task Cancellation_while_waiting_for_assessment_lock_leaves_no_partial_package()
    {
        var commands = new Commands(); using var services = database.NewServices(commands); var scenario = await NewScenario(services);
        string before = await Snapshot(scenario);
        await using var holder = database.NewContext(); await using var transaction = await holder.Database.BeginTransactionAsync();
        await holder.LockOwnedAssessmentAsync(scenario.Assessment.Id, scenario.Teacher.Id);
        commands.LockAttempt = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var pending = Import(services, scenario.Package, cancel.Token);
        try
        {
            await commands.LockAttempt.Task.WaitAsync(cancel.Token);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        }
        finally { cancel.Cancel(); await transaction.RollbackAsync(); }
        Assert.Equal(before, await Snapshot(scenario));
        Assert.Equal(EvidenceImportStatus.Imported, (await Import(services, scenario.Package)).Status);
    }

    [PostgresFact]
    public async Task Concurrent_cross_assessment_imports_share_student_identity_and_class_enrollment_safely()
    {
        var gate = new IdentityGate(); using var first = database.NewServices(gate); var scenario = await NewScenario(first);
        var assessment = await first.GetRequiredService<IAssessments>().CreateAsync(scenario.ClassId, AssessmentTestInputs.Valid() with
            { Criteria = [new("Understanding", "Explains the concept", 10), new("Clarity", "Organizes the answer", 5)] });
        var details = await first.GetRequiredService<IAssessmentDetails>().GetAsync(assessment.Id);
        var package = EvidenceFixtureFactory.Bind(scenario.ClassId, assessment.Id, details.Criteria[0].Id, details.Criteria[1].Id);
        package = package with { Students = package.Students.Select((s, i) => s with { ExternalStudentId = scenario.Package.Students[i].ExternalStudentId }).ToArray() };
        using var second = database.NewServices(gate); second.GetRequiredService<TeacherSession>().SignIn(scenario.Teacher);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        gate.Armed = true;
        var outcomes = await Task.WhenAll(Import(first, scenario.Package, timeout.Token), Import(second, package, timeout.Token)).WaitAsync(timeout.Token);
        Assert.All(outcomes, r => Assert.Equal(EvidenceImportStatus.Imported, r.Status));
        await using var fresh = database.NewContext();
        var external = package.Students.Select(s => s.ExternalStudentId).ToArray();
        Assert.Equal(11, await fresh.Students.CountAsync(s => external.Contains(s.ExternalId)));
        Assert.Equal(11, await fresh.Enrollments.CountAsync(e => e.ClassSectionId == scenario.ClassId));
        Assert.Equal(14, await fresh.AssessmentSessions.CountAsync(s => s.AssessmentId == assessment.Id || s.AssessmentId == scenario.Assessment.Id));
    }

    [PostgresFact]
    public async Task Imported_answers_require_fresh_delete_confirmation_and_cascade_without_deleting_enrollment()
    {
        using var services = database.NewServices(); var scenario = await NewScenario(services);
        var deletion = services.GetRequiredService<IAssessmentDeletion>(); var old = await deletion.PreviewAsync(scenario.Assessment.Id);
        Assert.Equal(0, old.AnsweredStudentCount); await Import(services, scenario.Package);
        var refreshed = Assert.IsType<AssessmentDeletePreview>(await deletion.ConfirmAsync(old));
        Assert.Equal(7, refreshed.AnsweredStudentCount);
        Assert.Null(await deletion.ConfirmAsync(refreshed));
        await using var fresh = database.NewContext();
        Assert.False(await fresh.Assessments.AnyAsync(a => a.Id == scenario.Assessment.Id));
        Assert.False(await fresh.AssessmentSessions.AnyAsync(s => s.AssessmentId == scenario.Assessment.Id));
        Assert.False(await fresh.SessionRubricScores.AnyAsync(s => s.AssessmentId == scenario.Assessment.Id));
        Assert.Equal(11, await fresh.Enrollments.CountAsync(e => e.ClassSectionId == scenario.ClassId));
        await Assert.ThrowsAsync<TeacherRequestException>(() => Import(services, scenario.Package));
    }

    private async Task<Dictionary<int, Guid>> StudentIds(Scenario scenario)
    {
        await using var context = database.NewContext(); var external = scenario.Package.Students.Select(s => s.ExternalStudentId).ToArray();
        var students = await context.Students.AsNoTracking().Where(s => external.Contains(s.ExternalId)).ToDictionaryAsync(s => s.ExternalId, s => s.Id);
        return scenario.Package.Students.Select((s, i) => (i, Id: students[s.ExternalStudentId])).ToDictionary(x => x.i, x => x.Id);
    }
    private async Task<string> Snapshot(Scenario scenario)
    {
        await using var c = database.NewContext(); Guid id = scenario.Assessment.Id;
        return JsonSerializer.Serialize(new
        {
            Students = await (from e in c.Enrollments.AsNoTracking() join s in c.Students.AsNoTracking() on e.StudentId equals s.Id
                              where e.ClassSectionId == scenario.ClassId orderby s.Id select s).ToArrayAsync(),
            Sessions = await c.AssessmentSessions.AsNoTracking().Where(s => s.AssessmentId == id).OrderBy(s => s.Id).ToArrayAsync(),
            Turns = await c.TranscriptEntries.AsNoTracking().Where(t => c.AssessmentSessions.Any(s => s.Id == t.SessionId && s.AssessmentId == id)).OrderBy(t => t.SessionId).ThenBy(t => t.Position).ToArrayAsync(),
            Scores = await c.SessionRubricScores.AsNoTracking().Where(s => s.AssessmentId == id).OrderBy(s => s.SessionId).ThenBy(s => s.CriterionId).ToArrayAsync(),
            Reviews = await c.TeacherReviews.AsNoTracking().Where(r => c.AssessmentSessions.Any(s => s.Id == r.SessionId && s.AssessmentId == id)).OrderBy(r => r.SessionId).ToArrayAsync()
        });
    }
    private sealed class Failure : DbTransactionInterceptor
    {
        internal bool Armed;
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default) => Armed ? throw new InvalidOperationException("Injected import commit failure.") : ValueTask.FromResult(result);
    }
    private sealed class Commands : DbCommandInterceptor
    {
        internal List<string> Sql { get; } = [];
        internal TaskCompletionSource? LockAttempt { get; set; }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Sql.Add(command.CommandText);
            if (command.CommandText.Contains("FOR UPDATE OF assessment")) LockAttempt?.TrySetResult();
            return ValueTask.FromResult(result);
        }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        { Sql.Add(command.CommandText); return ValueTask.FromResult(result); }
    }
    private sealed class IdentityGate : DbCommandInterceptor
    {
        internal bool Armed;
        private int arrivals;
        private readonly ConcurrentDictionary<Guid, byte> seen = new();
        private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Armed && command.CommandText.Contains("pg_advisory_xact_lock") && seen.TryAdd(eventData.Context!.ContextId.InstanceId, 0))
            {
                if (Interlocked.Increment(ref arrivals) == 2) ready.TrySetResult();
                await ready.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }
}
