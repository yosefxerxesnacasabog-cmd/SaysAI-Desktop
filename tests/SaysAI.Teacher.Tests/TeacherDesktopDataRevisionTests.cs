using Microsoft.Extensions.DependencyInjection;
using SaysAI.Teacher.Application;
using SaysAI.Teacher.Data;

namespace SaysAI.Teacher.Tests;

public sealed class TeacherDesktopDataRevisionTests
{
    private static ServiceProvider Services(bool signIn = true)
    {
        var services = new ServiceCollection().AddTeacherData("Host=127.0.0.1;Port=1;Database=unavailable;Timeout=1").BuildServiceProvider();
        if (signIn) services.GetRequiredService<TeacherSession>().SignIn(new(Guid.NewGuid(), "fictional@gmail.com", "test", "Fictional", null, "Teacher"));
        return services;
    }

    [Fact]
    public async Task Additive_production_capabilities_resolve_and_require_authentication()
    {
        using var services = Services(false);
        await Assert.ThrowsAsync<TeacherRequestException>(() => services.GetRequiredService<IClassEnrollments>().ListAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<TeacherRequestException>(() => services.GetRequiredService<IAssessmentListQueries>().ListAsync(Guid.NewGuid(), new()));
        await Assert.ThrowsAsync<TeacherRequestException>(() => services.GetRequiredService<IAssessmentRosterQueries>().GetRosterAsync(Guid.NewGuid(), new()));
        await Assert.ThrowsAsync<TeacherRequestException>(() => services.GetRequiredService<IAssessmentMaterials>().GetAsync(Guid.NewGuid(), Guid.NewGuid()));
        Assert.NotNull(services.GetRequiredService<IAssessments>()); Assert.NotNull(services.GetRequiredService<IAssessmentResults>());
    }

    [Fact]
    public async Task Invalid_query_parameters_fail_before_database_access()
    {
        using var s = Services(); var list = s.GetRequiredService<IAssessmentListQueries>(); var roster = s.GetRequiredService<IAssessmentRosterQueries>();
        await Assert.ThrowsAsync<TeacherRequestException>(() => s.GetRequiredService<IClassEnrollments>().ListAsync(Guid.Empty));
        await Assert.ThrowsAsync<TeacherRequestException>(() => list.ListAsync(Guid.Empty, new()));
        await Assert.ThrowsAsync<TeacherRequestException>(() => list.ListAsync(Guid.NewGuid(), null!));
        Assert.Equal("Sort", (await Assert.ThrowsAsync<TeacherRequestException>(() => list.ListAsync(Guid.NewGuid(), new(Sort: (AssessmentSort)99)))).Field);
        await Assert.ThrowsAsync<TeacherRequestException>(() => roster.GetRosterAsync(Guid.Empty, new()));
        await Assert.ThrowsAsync<TeacherRequestException>(() => roster.GetRosterAsync(Guid.NewGuid(), null!));
        Assert.Equal("page", (await Assert.ThrowsAsync<TeacherRequestException>(() => roster.GetRosterAsync(Guid.NewGuid(), new(Page: 0)))).Field);
        Assert.Equal("Sort", (await Assert.ThrowsAsync<TeacherRequestException>(() => roster.GetRosterAsync(Guid.NewGuid(), new(Sort: (RosterSort)99)))).Field);
        Assert.Equal("Status", (await Assert.ThrowsAsync<TeacherRequestException>(() => roster.GetRosterAsync(Guid.NewGuid(), new(Status: (AttemptStatus)99)))).Field);
        var materials = s.GetRequiredService<IAssessmentMaterials>();
        await Assert.ThrowsAsync<TeacherRequestException>(() => materials.GetAsync(Guid.Empty, Guid.NewGuid()));
        await Assert.ThrowsAsync<TeacherRequestException>(() => materials.GetAsync(Guid.NewGuid(), Guid.Empty));
    }

    [Theory]
    [InlineData("nul")]
    [InlineData("unicode")]
    public async Task Invalid_search_text_is_rejected_for_both_query_capabilities(string kind)
    {
        using var s = Services(); string search = kind == "nul" ? "bad\0" : "bad\ud800";
        Assert.Equal("Search", (await Assert.ThrowsAsync<TeacherRequestException>(() => s.GetRequiredService<IAssessmentListQueries>().ListAsync(Guid.NewGuid(), new(search)))).Field);
        Assert.Equal("Search", (await Assert.ThrowsAsync<TeacherRequestException>(() => s.GetRequiredService<IAssessmentRosterQueries>().GetRosterAsync(Guid.NewGuid(), new(Search: search)))).Field);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("6")]
    [InlineData("11")]
    [InlineData("12")]
    [InlineData("Grade 10")]
    [InlineData("07")]
    [InlineData("7.0")]
    [InlineData("seven")]
    public async Task New_class_rejects_noncanonical_or_unsupported_grade_levels(string grade)
    {
        using var s = Services();
        Assert.Equal("GradeLevel", (await Assert.ThrowsAsync<TeacherRequestException>(() => s.GetRequiredService<IClassSections>()
            .CreateAsync(new("Section", "Science", grade)))).Field);
    }

    [Fact]
    public async Task Read_queries_honor_cancellation_without_database_access()
    {
        using var s = Services(); var ct = new CancellationToken(true);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => s.GetRequiredService<IClassEnrollments>().ListAsync(Guid.NewGuid(), ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => s.GetRequiredService<IAssessmentListQueries>().ListAsync(Guid.NewGuid(), new(), ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => s.GetRequiredService<IAssessmentRosterQueries>().GetRosterAsync(Guid.NewGuid(), new(), ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => s.GetRequiredService<IAssessmentMaterials>().GetAsync(Guid.NewGuid(), Guid.NewGuid(), ct));
    }

    [Fact]
    public void Legacy_roster_constructor_retains_full_total_and_query_defaults_are_explicit()
    {
        var page = new AssessmentRosterPage(new(4, 3, 4), 1, 11, []);
        Assert.Equal(11, page.FilteredTotalStudents); Assert.Equal(10, AssessmentRosterPage.PageSize);
        Assert.Equal(new AssessmentRosterQuery(1, null, null, RosterSort.NameAscending), new AssessmentRosterQuery());
        Assert.Equal(new AssessmentListQuery(null, AssessmentSort.DeadlineAscending), new AssessmentListQuery());
    }

    [Fact]
    public void Evidence_fixture_has_exact_fictional_Filipino_names_without_changing_identity_or_participation_contracts()
    {
        var package = EvidenceContractTests.Package();
        Assert.Equal(new[] { "Althea Abad", "Gabriel Aquino", "Sofia Bautista", "Miguel Cruz", "Isabella Dela Cruz", "Rafael Garcia",
            "Andrea Lopez", "Daniel Mendoza", "Patricia Reyes", "Joshua Santos", "Maria Villanueva" }, package.Students.Select(s => s.DisplayName));
        Assert.Equal(4, package.Students.Count(s => s.Session is null));
        Assert.Equal(3, package.Students.Count(s => s.Session?.Status == AttemptStatus.InProgress));
        Assert.Equal(4, package.Students.Count(s => s.Session?.Status == AttemptStatus.Submitted));
        Assert.Equal("fictional-student-ph-01", package.Students[0].ExternalStudentId);
    }
}
