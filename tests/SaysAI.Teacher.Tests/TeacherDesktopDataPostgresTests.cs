using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SaysAI.Teacher.Application;
using SaysAI.Teacher.Data;

namespace SaysAI.Teacher.Tests;

public sealed class TeacherDesktopDataPostgresTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    [PostgresFact]
    public async Task Enrollment_query_includes_unattempted_students_and_is_owned_empty_and_stably_sorted()
    {
        using var s = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(s, database);
        var query = s.GetRequiredService<IClassEnrollments>(); var rows = await query.ListAsync(scenario.ClassId);
        Assert.Equal(11, rows.Count); Assert.Contains(rows, r => r.StudentId == scenario.Students[0]);
        Assert.Equal(rows.OrderBy(r => r.StudentName, StringComparer.Ordinal).ThenBy(r => r.StudentId), rows);
        Assert.Equal(rows, await query.ListAsync(scenario.ClassId));
        var empty = await s.GetRequiredService<IClassSections>().CreateAsync(new("Empty", "Science", "7"));
        Assert.Empty(await query.ListAsync(empty.Id));
        await Assert.ThrowsAsync<TeacherRequestException>(() => query.ListAsync(Guid.NewGuid()));
        using var other = database.NewServices(); var foreign = await BackendWorkflowScenario.CreateAsync(other, database);
        await Assert.ThrowsAsync<TeacherRequestException>(() => other.GetRequiredService<IClassEnrollments>().ListAsync(scenario.ClassId));
        Assert.Empty(rows.Select(r => r.StudentId).Intersect(foreign.Students.Values));
    }

    [PostgresFact]
    public async Task Assessment_search_is_case_insensitive_literal_and_preserves_unfiltered_compatibility()
    {
        using var s = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(s, database);
        var assessments = s.GetRequiredService<IAssessments>(); var query = s.GetRequiredService<IAssessmentListQueries>();
        var request = AssessmentTestInputs.Valid();
        var special = await assessments.CreateAsync(scenario.ClassId, request with { Title = "Oral %_\\ literal" });
        await assessments.CreateAsync(scenario.ClassId, request with { Title = "Oral ordinary" });
        var all = await query.ListAsync(scenario.ClassId, new()); Assert.Equal(3, all.Count);
        Assert.Equal(await assessments.ListAsync(scenario.ClassId), all);
        foreach (string? search in new string?[] { null, "", " \t " }) Assert.Equal(all, await query.ListAsync(scenario.ClassId, new(search)));
        Assert.Equal(3, (await query.ListAsync(scenario.ClassId, new("oRaL"))).Count);
        Assert.Equal(special.Id, Assert.Single(await query.ListAsync(scenario.ClassId, new("%_\\"))).Id);
        Assert.Empty(await query.ListAsync(scenario.ClassId, new("no matching title")));
        await Assert.ThrowsAsync<TeacherRequestException>(() => query.ListAsync(Guid.NewGuid(), new()));
        using var other = database.NewServices(); await BackendWorkflowScenario.CreateAsync(other, database);
        await Assert.ThrowsAsync<TeacherRequestException>(() => other.GetRequiredService<IAssessmentListQueries>().ListAsync(scenario.ClassId, new()));
    }

    [PostgresFact]
    public async Task Assessment_sort_modes_use_stable_documented_tie_breakers()
    {
        using var s = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(s, database);
        var assessments = s.GetRequiredService<IAssessments>(); var query = s.GetRequiredService<IAssessmentListQueries>();
        var input = AssessmentTestInputs.Valid();
        foreach (var item in new[] { ("A", 0), ("A", 0), ("B", -1), ("B", 1) })
            await assessments.CreateAsync(scenario.ClassId, input with { Title = item.Item1, Deadline = input.Deadline.AddDays(item.Item2) });
        var all = await assessments.ListAsync(scenario.ClassId);
        foreach (var mode in Enum.GetValues<AssessmentSort>())
        {
            var expected = mode switch
            {
                AssessmentSort.DeadlineDescending => all.OrderByDescending(a => a.Deadline).ThenBy(a => a.Title, StringComparer.Ordinal).ThenBy(a => a.Id),
                AssessmentSort.TitleAscending => all.OrderBy(a => a.Title, StringComparer.Ordinal).ThenBy(a => a.Deadline).ThenBy(a => a.Id),
                AssessmentSort.TitleDescending => all.OrderByDescending(a => a.Title, StringComparer.Ordinal).ThenBy(a => a.Deadline).ThenBy(a => a.Id),
                _ => all.OrderBy(a => a.Deadline).ThenBy(a => a.Title, StringComparer.Ordinal).ThenBy(a => a.Id)
            };
            Assert.Equal(expected.Select(a => a.Id), (await query.ListAsync(scenario.ClassId, new(Sort: mode))).Select(a => a.Id));
        }
    }

    [PostgresFact]
    public async Task Roster_filters_and_search_run_before_pagination_with_class_wide_counts_unchanged()
    {
        using var s = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(s, database);
        var query = s.GetRequiredService<IAssessmentRosterQueries>(); var old = s.GetRequiredService<IAssessmentResultReads>();
        var first = await query.GetRosterAsync(scenario.Assessment.Id, new()); var second = await query.GetRosterAsync(scenario.Assessment.Id, new(Page: 2));
        Assert.Equal(10, first.Students.Count); Assert.Single(second.Students); Assert.Equal(11, first.FilteredTotalStudents);
        Assert.Equal(new AttemptCounts(4, 3, 4), first.Counts); Assert.Equal(first.Counts, second.Counts);
        Assert.Equal((await old.GetRosterAsync(scenario.Assessment.Id, 1)).Students, first.Students);
        foreach (string search in new[] { "", " \t " })
            Assert.Equal(first.Students, (await query.GetRosterAsync(scenario.Assessment.Id, new(Search: search))).Students);
        var searched = await query.GetRosterAsync(scenario.Assessment.Id, new(Search: second.Students[0].StudentName.ToUpperInvariant()));
        Assert.Equal(second.Students[0], Assert.Single(searched.Students)); Assert.Equal(1, searched.FilteredTotalStudents);
        Assert.Equal(11, searched.TotalStudents); Assert.Equal(first.Counts, searched.Counts);
        foreach (var status in Enum.GetValues<AttemptStatus>())
        {
            var filtered = await query.GetRosterAsync(scenario.Assessment.Id, new(Status: status));
            Assert.Equal(status == AttemptStatus.InProgress ? 3 : 4, filtered.FilteredTotalStudents);
            Assert.All(filtered.Students, row => Assert.Equal(status, row.Status)); Assert.Equal(first.Counts, filtered.Counts);
        }
        var combined = await query.GetRosterAsync(scenario.Assessment.Id, new(Search: "Patricia", Status: AttemptStatus.Submitted));
        Assert.Single(combined.Students); Assert.Equal(1, combined.FilteredTotalStudents);
        var none = await query.GetRosterAsync(scenario.Assessment.Id, new(Search: "Patricia", Status: AttemptStatus.InProgress));
        Assert.Empty(none.Students); Assert.Equal(0, none.FilteredTotalStudents); Assert.Equal(11, none.TotalStudents);
        Assert.Equal(first.Counts, none.Counts);
        var noName = await query.GetRosterAsync(scenario.Assessment.Id, new(Search: "No Fictional Match"));
        Assert.Empty(noName.Students); Assert.Equal(0, noName.FilteredTotalStudents); Assert.Equal(first.Counts, noName.Counts);
        Assert.Empty((await query.GetRosterAsync(scenario.Assessment.Id, new(Page: 3))).Students);
        Assert.Empty((await query.GetRosterAsync(scenario.Assessment.Id, new(Page: int.MaxValue, Search: "Patricia"))).Students);
        await s.GetRequiredService<IAssessmentResults>().SaveDecisionAsync(scenario.SubmittedSessionId, new(8, null));
        var reviewed = await query.GetRosterAsync(scenario.Assessment.Id, new(Status: AttemptStatus.Submitted));
        Assert.Equal(4, reviewed.FilteredTotalStudents); Assert.Equal(first.Counts, reviewed.Counts);
        Assert.Contains(reviewed.Students, r => r.StudentId == scenario.Students[7] && r.Reviewed);
        using var other = database.NewServices(); await BackendWorkflowScenario.CreateAsync(other, database);
        await Assert.ThrowsAsync<TeacherRequestException>(() => other.GetRequiredService<IAssessmentRosterQueries>().GetRosterAsync(scenario.Assessment.Id, new()));
        await Assert.ThrowsAsync<TeacherRequestException>(() => query.GetRosterAsync(Guid.NewGuid(), new()));
    }

    [PostgresFact]
    public async Task Roster_literal_wildcards_and_all_sort_modes_preserve_stable_ties()
    {
        using var s = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(s, database);
        await using (var setup = database.NewContext())
        {
            foreach (string name in new[] { "ZZ Fictional %_\\ Literal", "ZZ Same Fictional Name", "ZZ Same Fictional Name" })
            {
                var student = new Student { Id = Guid.NewGuid(), ExternalId = Guid.NewGuid().ToString("N"), Name = name };
                setup.Students.Add(student); setup.Enrollments.Add(new() { ClassSectionId = scenario.ClassId, StudentId = student.Id });
            }
            await setup.SaveChangesAsync();
        }
        var query = s.GetRequiredService<IAssessmentRosterQueries>();
        Assert.Single((await query.GetRosterAsync(scenario.Assessment.Id, new(Search: "%_\\"))).Students);
        var all = (await query.GetRosterAsync(scenario.Assessment.Id, new())).Students
            .Concat((await query.GetRosterAsync(scenario.Assessment.Id, new(Page: 2))).Students).ToArray();
        foreach (var sort in Enum.GetValues<RosterSort>())
        {
            var expected = sort switch
            {
                RosterSort.NameDescending => all.OrderByDescending(r => r.StudentName, StringComparer.Ordinal).ThenBy(r => r.StudentId),
                RosterSort.StatusAscending => all.OrderBy(r => r.Status).ThenBy(r => r.StudentName, StringComparer.Ordinal).ThenBy(r => r.StudentId),
                RosterSort.StatusDescending => all.OrderByDescending(r => r.Status).ThenBy(r => r.StudentName, StringComparer.Ordinal).ThenBy(r => r.StudentId),
                _ => all.OrderBy(r => r.StudentName, StringComparer.Ordinal).ThenBy(r => r.StudentId)
            };
            var a = await query.GetRosterAsync(scenario.Assessment.Id, new(Sort: sort)); var b = await query.GetRosterAsync(scenario.Assessment.Id, new(Page: 2, Sort: sort));
            Assert.Equal(expected.Select(r => r.StudentId), a.Students.Concat(b.Students).Select(r => r.StudentId));
            Assert.Equal(14, a.TotalStudents); Assert.Equal(14, a.FilteredTotalStudents); Assert.Equal(new AttemptCounts(7, 3, 4), a.Counts);
        }
    }

    [PostgresFact]
    public async Task Attachment_read_returns_exact_bytes_and_rejects_missing_foreign_or_mismatched_identity()
    {
        using var s = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(s, database);
        var details = await s.GetRequiredService<IAssessmentDetails>().GetAsync(scenario.Assessment.Id); var metadata = Assert.Single(details.Materials);
        var query = s.GetRequiredService<IAssessmentMaterials>();
        var content = await query.GetAsync(scenario.Assessment.Id, metadata.Id);
        await using (var fresh = database.NewContext())
        {
            var stored = await fresh.LearningMaterials.AsNoTracking().SingleAsync(m => m.Id == metadata.Id);
            Assert.Equal(stored.FileName, content.FileName); Assert.Equal(stored.ContentType, content.ContentType); Assert.Equal(stored.Content, content.Content.ToArray());
        }
        Assert.Equal(metadata.Id, content.MaterialId); Assert.Equal(metadata.ByteLength, content.Content.Length);
        await Assert.ThrowsAsync<TeacherRequestException>(() => query.GetAsync(scenario.Assessment.Id, Guid.NewGuid()));
        var otherAssessment = await s.GetRequiredService<IAssessments>().CreateAsync(scenario.ClassId, AssessmentTestInputs.Valid());
        await Assert.ThrowsAsync<TeacherRequestException>(() => query.GetAsync(otherAssessment.Id, metadata.Id));
        using var other = database.NewServices(); await BackendWorkflowScenario.CreateAsync(other, database);
        await Assert.ThrowsAsync<TeacherRequestException>(() => other.GetRequiredService<IAssessmentMaterials>().GetAsync(scenario.Assessment.Id, metadata.Id));
        var repeated = await s.GetRequiredService<IAssessmentDetails>().GetAsync(scenario.Assessment.Id);
        Assert.Equal(details.Materials, repeated.Materials); // Existing SQL-projection regression also remains intact.
    }

    [PostgresFact]
    public async Task Canonical_grades_are_accepted_and_historical_stored_grade_strings_remain_readable()
    {
        using var s = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(s, database);
        var classes = s.GetRequiredService<IClassSections>();
        foreach (string grade in new[] { "7", "8", "9", "10" })
        {
            var created = await classes.CreateAsync(new("Canonical grade", "Science", $" {grade} "));
            Assert.Equal(grade, created.GradeLevel);
            await using var fresh = database.NewContext(); Assert.Equal(grade, (await fresh.ClassSections.SingleAsync(c => c.Id == created.Id)).GradeLevel);
        }
        await using (var setup = database.NewContext()) await setup.ClassSections.Where(c => c.Id == scenario.ClassId)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.GradeLevel, "Historical Grade 12"));
        Assert.Equal("Historical Grade 12", Assert.Single(await classes.ListAsync(), c => c.Id == scenario.ClassId).GradeLevel);
    }

    [PostgresFact]
    public async Task Manila_PM_noon_and_midnight_deadlines_persist_through_create_edit_and_fresh_services()
    {
        using var s = database.NewServices(); var scenario = await BackendWorkflowScenario.CreateAsync(s, database);
        DateTimeOffset pm = new(2027, 1, 15, 15, 30, 0, TimeSpan.FromHours(8));
        var assessments = s.GetRequiredService<IAssessments>();
        var created = await assessments.CreateAsync(scenario.ClassId, AssessmentTestInputs.Valid() with { Deadline = pm });
        Assert.Equal(new DateTimeOffset(2027, 1, 15, 7, 30, 0, TimeSpan.Zero), created.Deadline);
        await using (var fresh = database.NewContext())
            Assert.Equal(pm.ToUniversalTime(), (await fresh.Assessments.AsNoTracking().SingleAsync(a => a.Id == created.Id)).Deadline);
        foreach (var value in new[] { pm, new DateTimeOffset(2027, 1, 15, 12, 0, 0, TimeSpan.FromHours(8)), new DateTimeOffset(2027, 1, 15, 0, 0, 0, TimeSpan.FromHours(8)) })
        {
            await assessments.EditAsync(created.Id, new("Deadline verification", value));
            using var reopened = database.NewServices(); reopened.GetRequiredService<TeacherSession>().SignIn(scenario.Teacher);
            var actual = (await reopened.GetRequiredService<IAssessmentDetails>().GetAsync(created.Id)).Assessment.Deadline;
            Assert.Equal(value.ToUniversalTime(), actual); Assert.Equal(TimeSpan.Zero, actual.Offset);
            Assert.Equal(value.DateTime, actual.ToOffset(TimeSpan.FromHours(8)).DateTime);
            Assert.Equal(value.ToString("yyyy-MM-dd hh:mm tt", CultureInfo.InvariantCulture), actual.ToOffset(TimeSpan.FromHours(8)).ToString("yyyy-MM-dd hh:mm tt", CultureInfo.InvariantCulture));
        }
    }

    [PostgresFact] public Task Second_teacher_edit_survives_fresh_services_without_changing_original_AI() => VerifyTeacherEdits(false);
    [PostgresFact] public Task Missing_AI_stays_unavailable_after_two_teacher_edits_and_fresh_services() => VerifyTeacherEdits(true);

    private async Task VerifyTeacherEdits(bool missingAi)
    {
        BackendWorkflowScenario scenario; string original; StudentAssessmentResult initial; TeacherDecision second;
        using (var s = database.NewServices())
        {
            scenario = await BackendWorkflowScenario.CreateAsync(s, database, missingAi);
            original = await scenario.EvidenceSnapshotAsync(database); var results = s.GetRequiredService<IAssessmentResults>();
            initial = await results.GetAsync(scenario.Assessment.Id, scenario.Students[7]);
            await results.SaveDecisionAsync(scenario.SubmittedSessionId, new(8.25m, "First teacher decision"));
            second = await results.SaveDecisionAsync(scenario.SubmittedSessionId, new(9.75m, "Second teacher decision"));
        }
        using var fresh = database.NewServices();
        Assert.Equal(scenario.Teacher, await fresh.GetRequiredService<ITeacherAccounts>().SignInAsync(scenario.Teacher.Gmail, "a strong test password"));
        var read = await fresh.GetRequiredService<IAssessmentResults>().GetAsync(scenario.Assessment.Id, scenario.Students[7]);
        Assert.Equal(second, read.Decision); Assert.Equal(9.75m, read.Decision!.FinalPoints); Assert.Equal("Second teacher decision", read.Decision.Feedback);
        Assert.Equal(initial.AiSuggestedPoints, read.AiSuggestedPoints); Assert.Equal(initial.AiSummary, read.AiSummary);
        Assert.Equal(initial.Rubric, read.Rubric); Assert.Equal(initial.Conversation, read.Conversation);
        if (missingAi) Assert.Null(read.AiSuggestedPoints); else Assert.NotNull(read.AiSuggestedPoints);
        Assert.Equal(AttemptStatus.Submitted, read.Student.Status); Assert.True(read.Student.Reviewed);
        await using var context = database.NewContext(); Assert.Equal(1, await context.TeacherReviews.CountAsync(r => r.SessionId == scenario.SubmittedSessionId));
        Assert.Equal(original, await scenario.EvidenceSnapshotAsync(database));
    }
}
