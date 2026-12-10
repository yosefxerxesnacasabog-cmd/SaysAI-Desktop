using System.Data.Common;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using SaysAI.Teacher.Application;
using SaysAI.Teacher.Data;

namespace SaysAI.Teacher.Tests;

public sealed class AssessmentPostgresTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private static async Task<(TeacherIdentity Teacher, ClassSectionDetails Class)> Owner(ServiceProvider services)
    {
        string unique = Guid.NewGuid().ToString("N");
        var teacher = await services.GetRequiredService<ITeacherAccounts>().RegisterAsync(new(
            $"fictional{unique}@gmail.com", unique, "Fictional", null, "Teacher", "a strong test password", "a strong test password"));
        services.GetRequiredService<TeacherSession>().SignIn(teacher);
        return (teacher, await services.GetRequiredService<IClassSections>().CreateAsync(new("Fictional-A", "Science", "10")));
    }

    [PostgresFact]
    public async Task Custom_aggregate_persists_all_supported_materials_and_details_are_metadata_only()
    {
        var commands = new Commands();
        using var services = database.NewServices(commands);
        var owner = await Owner(services);
        var originalMaterials = AssessmentTestInputs.Materials();
        // Capture independent expectations before the call; never regenerate ZIPs for byte comparisons.
        var expectedMaterials = originalMaterials.Select(m => m with { Content = m.Content.ToArray() }).ToArray();
        var request = AssessmentTestInputs.Valid() with { Materials = originalMaterials
            .Select(m => m with { ContentType = "application/octet-stream" }).ToArray() };
        var summary = await services.GetRequiredService<IAssessments>().CreateAsync(owner.Class.Id, request);
        Assert.Equal("Plant explanation", summary.Title);
        Assert.Equal(request.Description.Trim(), summary.Description);
        Assert.Equal(request.Deadline.ToUniversalTime(), summary.Deadline);
        Assert.Equal(TimeSpan.Zero, summary.Deadline.Offset);
        await using (var fresh = database.NewContext())
        {
            var persisted = await fresh.Assessments.SingleAsync(a => a.Id == summary.Id);
            Assert.Equal(summary.ClassSectionId, persisted.ClassSectionId);
            Assert.Equal(summary.Title, persisted.Title);
            var questions = await fresh.AssessmentQuestions.Where(q => q.AssessmentId == summary.Id).OrderBy(q => q.Position).ToArrayAsync();
            Assert.Equal(new[] { 1, 2 }, questions.Select(q => q.Position));
            Assert.Equal(request.Questions.Select(q => q.Text.Trim()), questions.Select(q => q.Text));
            var criteria = await fresh.RubricCriteria.Where(c => c.AssessmentId == summary.Id).OrderBy(c => c.Position).ToArrayAsync();
            Assert.Equal(request.Criteria.Select(c => c.MaxPoints), criteria.Select(c => c.MaxPoints));
            var materials = await fresh.LearningMaterials.Where(m => m.AssessmentId == summary.Id).ToArrayAsync();
            Assert.Equal(4, materials.Length);
            foreach (var input in expectedMaterials)
            {
                var stored = Assert.Single(materials, m => m.FileName == input.FileName);
                Assert.Equal(input.ContentType, stored.ContentType); Assert.Equal(input.Content.ToArray(), stored.Content);
            }
        }
        using var reopened = database.NewServices(commands);
        reopened.GetRequiredService<TeacherSession>().SignIn(owner.Teacher);
        commands.Sql.Clear();
        var details = await reopened.GetRequiredService<IAssessmentDetails>().GetAsync(summary.Id);
        Assert.Equal(summary, details.Assessment);
        Assert.Equal(new[] { 1, 2 }, details.Criteria.Select(c => c.Position));
        Assert.All(details.Criteria, c => Assert.NotEqual(Guid.Empty, c.Id));
        Assert.Equal(request.Materials.OrderBy(m => m.FileName).Select(m => (long)m.Content.Length), details.Materials.Select(m => m.ByteLength));
        var repeated = await reopened.GetRequiredService<IAssessmentDetails>().GetAsync(summary.Id);
        Assert.Equal(details.Criteria, repeated.Criteria); Assert.Equal(details.Questions, repeated.Questions); Assert.Equal(details.Materials, repeated.Materials);
        Assert.Equal(summary, Assert.Single(await reopened.GetRequiredService<IAssessments>().ListAsync(owner.Class.Id)));
        Assert.Contains(commands.Sql, sql => sql.Contains("length(", StringComparison.OrdinalIgnoreCase) && sql.Contains("\"Content\""));
        Assert.All(commands.Sql, sql => Assert.False(Regex.IsMatch(sql, """(?:SELECT|,)\s+\w+\."Content"(?:\s+AS|,|\s+FROM)"""), sql));
        Assert.DoesNotContain(commands.Sql, sql => sql.Contains("assessment_sessions") || sql.Contains("transcript_entries"));
    }

    [PostgresFact]
    public async Task List_is_empty_for_owned_class_and_ordered_by_deadline_title_and_id()
    {
        using var services = database.NewServices(); var owner = await Owner(services);
        var assessments = services.GetRequiredService<IAssessments>();
        Assert.Empty(await assessments.ListAsync(owner.Class.Id));
        var input = AssessmentTestInputs.Valid();
        var a = await assessments.CreateAsync(owner.Class.Id, input with { Title = "B" });
        var b = await assessments.CreateAsync(owner.Class.Id, input with { Title = "A" });
        var c = await assessments.CreateAsync(owner.Class.Id, input with { Title = "A" });
        var early = await assessments.CreateAsync(owner.Class.Id, input with { Title = "Z", Deadline = input.Deadline.AddDays(-1) });
        Guid[] expected = new[] { early, a, b, c }.OrderBy(x => x.Deadline).ThenBy(x => x.Title, StringComparer.Ordinal).ThenBy(x => x.Id).Select(x => x.Id).ToArray();
        Assert.Equal(expected, (await assessments.ListAsync(owner.Class.Id)).Select(a => a.Id));
        Assert.Equal(expected, (await assessments.ListAsync(owner.Class.Id)).Select(a => a.Id));
    }

    [PostgresFact]
    public async Task Foreign_and_nonexistent_references_are_unavailable_for_every_operation()
    {
        using var ownerServices = database.NewServices(); var owner = await Owner(ownerServices);
        using var otherServices = database.NewServices(); var other = await Owner(otherServices);
        var created = await ownerServices.GetRequiredService<IAssessments>().CreateAsync(owner.Class.Id, AssessmentTestInputs.Valid());
        var otherAssessments = otherServices.GetRequiredService<IAssessments>();
        foreach (var classId in new[] { owner.Class.Id, Guid.NewGuid() })
        {
            await Assert.ThrowsAsync<TeacherRequestException>(() => otherAssessments.ListAsync(classId));
            await Assert.ThrowsAsync<TeacherRequestException>(() => otherAssessments.CreateAsync(classId, AssessmentTestInputs.Valid()));
        }
        foreach (var assessmentId in new[] { created.Id, Guid.NewGuid() })
        {
            await Assert.ThrowsAsync<TeacherRequestException>(() => otherServices.GetRequiredService<IAssessmentDetails>().GetAsync(assessmentId));
            await Assert.ThrowsAsync<TeacherRequestException>(() => otherAssessments.EditAsync(assessmentId, new("Changed", DateTimeOffset.UtcNow)));
        }
        Assert.Empty(await otherAssessments.ListAsync(other.Class.Id));
        Assert.Equal(created, (await ownerServices.GetRequiredService<IAssessmentDetails>().GetAsync(created.Id)).Assessment);
    }

    [PostgresFact]
    public async Task Saved_rubric_copies_are_independent_ordered_and_survive_deletion_of_one_assessment()
    {
        using var services = database.NewServices(); var owner = await Owner(services);
        var source = await services.GetRequiredService<IReusableRubrics>().CreateAsync(new("Reusable", AssessmentTestInputs.Valid().Criteria));
        var request = AssessmentTestInputs.Valid() with { Criteria = [], ReusableRubricId = source.Id };
        var assessments = services.GetRequiredService<IAssessments>();
        var first = await assessments.CreateAsync(owner.Class.Id, request);
        var second = await assessments.CreateAsync(owner.Class.Id, request);
        var firstDetails = await services.GetRequiredService<IAssessmentDetails>().GetAsync(first.Id);
        var secondDetails = await services.GetRequiredService<IAssessmentDetails>().GetAsync(second.Id);
        Assert.Empty(firstDetails.Criteria.Select(c => c.Id).Intersect(secondDetails.Criteria.Select(c => c.Id)));
        Assert.All(firstDetails.Criteria.Concat(secondDetails.Criteria), c => Assert.NotEqual(source.Id, c.Id));
        foreach (var details in new[] { firstDetails, secondDetails })
        {
            Assert.Equal(new[] { 1, 2 }, details.Criteria.Select(c => c.Position));
            Assert.Equal(source.Criteria, details.Criteria.Select(c => new RubricCriterionInput(c.Name, c.Description, c.MaxPoints)).ToArray());
        }
        var deletion = services.GetRequiredService<IAssessmentDeletion>();
        Assert.Null(await deletion.ConfirmAsync(await deletion.PreviewAsync(first.Id)));
        await using var fresh = database.NewContext();
        Assert.False(await fresh.Assessments.AnyAsync(a => a.Id == first.Id));
        Assert.False(await fresh.RubricCriteria.AnyAsync(c => c.AssessmentId == first.Id));
        Assert.Equal(2, await fresh.RubricCriteria.CountAsync(c => c.AssessmentId == second.Id));
        var unchanged = await services.GetRequiredService<IReusableRubrics>().GetAsync(source.Id);
        Assert.Equal(source.Title, unchanged.Title); Assert.Equal(source.Criteria, unchanged.Criteria);
    }

    [PostgresFact]
    public async Task Foreign_missing_and_excessive_saved_rubrics_reject_creation_atomically()
    {
        using var services = database.NewServices(); var owner = await Owner(services);
        using var other = database.NewServices(); await Owner(other);
        var foreign = await other.GetRequiredService<IReusableRubrics>().CreateAsync(new("Foreign", AssessmentTestInputs.Valid().Criteria));
        // Existing library permits this aggregate; assessment intake must reject it without changing library behavior.
        var excessive = await services.GetRequiredService<IReusableRubrics>().CreateAsync(new("Too large",
            [new("One", "Description", 99_999_999.99m), new("Two", "Description", 0.01m)]));
        foreach (var id in new[] { foreign.Id, Guid.NewGuid(), excessive.Id })
        {
            var request = AssessmentTestInputs.Valid() with { Criteria = [], ReusableRubricId = id };
            await Assert.ThrowsAsync<TeacherRequestException>(() => services.GetRequiredService<IAssessments>().CreateAsync(owner.Class.Id, request));
        }
        await using var fresh = database.NewContext();
        Assert.Empty(await fresh.Assessments.Where(a => a.ClassSectionId == owner.Class.Id).ToListAsync());
        Assert.Equal(2, await fresh.Set<ReusableRubricCriterion>().CountAsync(c => c.RubricId == excessive.Id));
    }

    [PostgresFact]
    public async Task Invalid_creation_leaves_no_partial_aggregate_and_exact_maximum_total_is_allowed()
    {
        using var services = database.NewServices(); var owner = await Owner(services);
        var assessments = services.GetRequiredService<IAssessments>();
        var input = AssessmentTestInputs.Valid();
        var invalid = new[]
        {
            input with { Title = " " }, input with { Questions = [] },
            input with { Criteria = [new("One", "Description", 0.001m)] },
            input with { Criteria = [new("One", "Description", 99_999_999.99m), new("Two", "Description", 0.01m)] },
            input with { Materials = [new("bad.pdf", "application/pdf", new byte[] { 1 })] }
        };
        foreach (var request in invalid)
            await Assert.ThrowsAsync<TeacherRequestException>(() => assessments.CreateAsync(owner.Class.Id, request));
        await using (var check = database.NewContext()) Assert.False(await check.Assessments.AnyAsync(a => a.ClassSectionId == owner.Class.Id));
        var valid = await assessments.CreateAsync(owner.Class.Id, input with { Criteria =
            [new("One", "Description", 99_999_999.98m), new("Two", "Description", 0.01m)] });
        await using var fresh = database.NewContext();
        Assert.Equal(99_999_999.99m, await fresh.RubricCriteria.Where(c => c.AssessmentId == valid.Id).SumAsync(c => c.MaxPoints));
    }

    [PostgresFact]
    public async Task Edit_preserves_immutable_aggregate_evidence_and_teacher_review()
    {
        using var services = database.NewServices(); var owner = await Owner(services);
        var assessments = services.GetRequiredService<IAssessments>();
        var originalMaterials = AssessmentTestInputs.Materials();
        var expectedMaterials = originalMaterials.Select(m => m with { Content = m.Content.ToArray() }).ToArray();
        var created = await assessments.CreateAsync(owner.Class.Id, AssessmentTestInputs.Valid() with { Materials = originalMaterials });
        var before = await services.GetRequiredService<IAssessmentDetails>().GetAsync(created.Id);
        Guid studentId = Guid.NewGuid(), sessionId = Guid.NewGuid();
        var time = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
        string evidenceBefore;
        await using (var setup = database.NewContext())
        {
            setup.AddRange(new Student { Id = studentId, ExternalId = Guid.NewGuid().ToString("N"), Name = "Fictional Student" },
                new Enrollment { StudentId = studentId, ClassSectionId = owner.Class.Id },
                new AssessmentSession { Id = sessionId, AssessmentId = created.Id, ClassSectionId = owner.Class.Id, StudentId = studentId,
                    ExternalId = Guid.NewGuid().ToString("N"), Status = AttemptStatus.Submitted, HasSavedAnswers = true,
                    StartedAt = time, SubmittedAt = time.AddMinutes(1), AiSummary = "Original AI evidence", AiSuggestedPoints = 7.25m },
                new TranscriptEntry { SessionId = sessionId, Position = 1, Speaker = TranscriptSpeaker.Student, Text = "A fictional answer." },
                new SessionRubricScore { SessionId = sessionId, AssessmentId = created.Id, CriterionId = before.Criteria[0].Id,
                    SuggestedPoints = 7.25m, Evidence = "Original evidence" },
                new TeacherReview { SessionId = sessionId, TeacherId = owner.Teacher.Id, FinalPoints = 8.5m,
                    Feedback = "Original teacher feedback", ReviewedAt = time.AddMinutes(2) });
            await setup.SaveChangesAsync();
            evidenceBefore = await EvidenceSnapshot(setup, created.Id);
        }
        var edited = await assessments.EditAsync(created.Id, new(" Revised description ", created.Deadline.AddDays(-1).ToOffset(TimeSpan.FromHours(8))));
        var after = await services.GetRequiredService<IAssessmentDetails>().GetAsync(created.Id);
        Assert.Equal("Revised description", edited.Description); Assert.Equal(created.Deadline.AddDays(-1), edited.Deadline);
        Assert.Equal(TimeSpan.Zero, edited.Deadline.Offset);
        Assert.Equal(created.Id, edited.Id); Assert.Equal(created.Title, edited.Title); Assert.Equal(created.ClassSectionId, edited.ClassSectionId);
        Assert.Equal(before.Criteria, after.Criteria); Assert.Equal(before.Questions, after.Questions); Assert.Equal(before.Materials, after.Materials);
        await using var fresh = database.NewContext();
        Assert.Equal(evidenceBefore, await EvidenceSnapshot(fresh, created.Id));
        var storedMaterials = await fresh.LearningMaterials.Where(m => m.AssessmentId == created.Id).ToArrayAsync();
        foreach (var material in expectedMaterials)
            Assert.Equal(material.Content.ToArray(), Assert.Single(storedMaterials, m => m.FileName == material.FileName).Content);
        var deletion = services.GetRequiredService<IAssessmentDeletion>();
        var preview = await deletion.PreviewAsync(created.Id); Assert.Equal(1, preview.AnsweredStudentCount);
        Assert.Null(await deletion.ConfirmAsync(preview));
        await using var deleted = database.NewContext();
        Assert.False(await deleted.Assessments.AnyAsync(a => a.Id == created.Id));
        Assert.False(await deleted.AssessmentQuestions.AnyAsync(q => q.AssessmentId == created.Id));
        Assert.False(await deleted.LearningMaterials.AnyAsync(m => m.AssessmentId == created.Id));
        Assert.False(await deleted.TeacherReviews.AnyAsync(r => r.SessionId == sessionId));
        Assert.True(await deleted.Enrollments.AnyAsync(e => e.StudentId == studentId && e.ClassSectionId == owner.Class.Id));
    }

    [PostgresFact]
    public async Task Failed_create_commit_rolls_back_all_aggregate_records()
    {
        var failure = new FailingCommit(); using var services = database.NewServices(failure); var owner = await Owner(services);
        failure.Armed = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => services.GetRequiredService<IAssessments>().CreateAsync(owner.Class.Id,
            AssessmentTestInputs.Valid() with { Materials = AssessmentTestInputs.Materials() }));
        await using var fresh = database.NewContext();
        Assert.False(await fresh.Assessments.AnyAsync(a => a.ClassSectionId == owner.Class.Id));
        Assert.False(await fresh.AssessmentQuestions.AnyAsync(q => !fresh.Assessments.Any(a => a.Id == q.AssessmentId)));
        Assert.False(await fresh.RubricCriteria.AnyAsync(c => !fresh.Assessments.Any(a => a.Id == c.AssessmentId)));
        Assert.False(await fresh.LearningMaterials.AnyAsync(m => !fresh.Assessments.Any(a => a.Id == m.AssessmentId)));
    }

    [PostgresFact]
    public async Task Failed_edit_commit_preserves_previous_description_and_deadline()
    {
        var failure = new FailingCommit(); using var services = database.NewServices(failure); var owner = await Owner(services);
        var assessments = services.GetRequiredService<IAssessments>();
        var created = await assessments.CreateAsync(owner.Class.Id, AssessmentTestInputs.Valid());
        failure.Armed = true;
        await Assert.ThrowsAsync<InvalidOperationException>(() => assessments.EditAsync(created.Id, new("Should roll back", created.Deadline.AddDays(1))));
        await using var fresh = database.NewContext(); var persisted = await fresh.Assessments.SingleAsync(a => a.Id == created.Id);
        Assert.Equal(created.Description, persisted.Description); Assert.Equal(created.Deadline, persisted.Deadline);
    }

    [PostgresFact]
    public async Task Edit_waits_for_the_shared_assessment_write_lock()
    {
        var commands = new Commands(); using var services = database.NewServices(commands); var owner = await Owner(services);
        var assessments = services.GetRequiredService<IAssessments>(); var created = await assessments.CreateAsync(owner.Class.Id, AssessmentTestInputs.Valid());
        await using var holder = database.NewContext(); await using var transaction = await holder.Database.BeginTransactionAsync();
        await holder.LockOwnedAssessmentAsync(created.Id, owner.Teacher.Id);
        commands.SignalLock = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var editing = assessments.EditAsync(created.Id, new("Serialized edit", created.Deadline), timeout.Token);
        try
        {
            await commands.SignalLock.Task.WaitAsync(timeout.Token);
            Assert.False(editing.IsCompleted);
        }
        finally { await transaction.RollbackAsync(); }
        Assert.Equal("Serialized edit", (await editing).Description);
    }

    private static async Task<string> EvidenceSnapshot(TeacherDbContext context, Guid id) => JsonSerializer.Serialize(new
    {
        Sessions = await context.AssessmentSessions.AsNoTracking().Where(s => s.AssessmentId == id).ToArrayAsync(),
        Turns = await context.TranscriptEntries.AsNoTracking().Where(t => context.AssessmentSessions.Any(s => s.Id == t.SessionId && s.AssessmentId == id)).ToArrayAsync(),
        Scores = await context.SessionRubricScores.AsNoTracking().Where(s => s.AssessmentId == id).ToArrayAsync(),
        Reviews = await context.TeacherReviews.AsNoTracking().Where(r => context.AssessmentSessions.Any(s => s.Id == r.SessionId && s.AssessmentId == id)).ToArrayAsync()
    });

    private sealed class Commands : DbCommandInterceptor
    {
        internal List<string> Sql { get; } = [];
        internal TaskCompletionSource? SignalLock { get; set; }
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Sql.Add(command.CommandText);
            if (command.CommandText.Contains("FOR UPDATE OF assessment")) SignalLock?.TrySetResult();
            return ValueTask.FromResult(result);
        }
    }

    private sealed class FailingCommit : DbTransactionInterceptor
    {
        internal bool Armed { get; set; }
        public override ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default) => Armed
                ? throw new InvalidOperationException("Injected assessment commit failure.") : ValueTask.FromResult(result);
    }
}
