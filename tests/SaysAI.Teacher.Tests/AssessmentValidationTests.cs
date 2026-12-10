using Microsoft.Extensions.DependencyInjection;
using SaysAI.Teacher.Application;
using SaysAI.Teacher.Data;

namespace SaysAI.Teacher.Tests;

public sealed class AssessmentValidationTests
{
    private static ServiceProvider Services(bool signedIn = true)
    {
        var services = new ServiceCollection().AddTeacherData("Host=127.0.0.1;Port=1;Database=unavailable;Timeout=1").BuildServiceProvider();
        if (signedIn) services.GetRequiredService<TeacherSession>().SignIn(new(Guid.NewGuid(), "fictional@gmail.com", "0001", "Test", null, "Teacher"));
        return services;
    }

    [Fact]
    public async Task Registered_assessment_capabilities_require_authentication_before_database_access()
    {
        using var services = Services(signedIn: false);
        var assessments = services.GetRequiredService<IAssessments>();
        var details = services.GetRequiredService<IAssessmentDetails>();
        await Assert.ThrowsAsync<TeacherRequestException>(() => assessments.ListAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<TeacherRequestException>(() => assessments.CreateAsync(Guid.NewGuid(), AssessmentTestInputs.Valid()));
        await Assert.ThrowsAsync<TeacherRequestException>(() => assessments.EditAsync(Guid.NewGuid(), new("Description", DateTimeOffset.UtcNow)));
        await Assert.ThrowsAsync<TeacherRequestException>(() => details.GetAsync(Guid.NewGuid()));
    }

    [Theory]
    [InlineData("title-blank", "Title")]
    [InlineData("title-long", "Title")]
    [InlineData("description", "Description")]
    [InlineData("deadline", "Deadline")]
    [InlineData("questions-empty", "Questions")]
    [InlineData("questions-null", "Questions")]
    [InlineData("question-blank", "Questions[0].Text")]
    [InlineData("question-null", "Questions[0].Text")]
    [InlineData("criteria-empty", "Criteria")]
    [InlineData("criteria-null", "Criteria")]
    [InlineData("criteria-both", "Criteria")]
    [InlineData("rubric-empty-id", "Criteria")]
    [InlineData("criterion-null", "Criteria[0]")]
    [InlineData("criterion-name", "Criteria[0].Name")]
    [InlineData("criterion-long", "Criteria[0].Name")]
    [InlineData("criterion-description", "Criteria[0].Description")]
    [InlineData("points-zero", "Criteria[0].MaxPoints")]
    [InlineData("points-negative", "Criteria[0].MaxPoints")]
    [InlineData("points-precision", "Criteria[0].MaxPoints")]
    [InlineData("points-overflow", "Criteria[0].MaxPoints")]
    [InlineData("points-total", "Criteria")]
    [InlineData("materials-null", "Materials")]
    [InlineData("material-null", "Materials[0]")]
    [InlineData("material-invalid", "Materials[0].Content")]
    [InlineData("nul-text", "Title")]
    [InlineData("invalid-unicode", "Title")]
    public async Task Rejects_invalid_configuration_before_connecting(string scenario, string field)
    {
        using var services = Services();
        var request = AssessmentTestInputs.Valid();
        request = scenario switch
        {
            "title-blank" => request with { Title = " " }, "title-long" => request with { Title = new('x', 161) },
            "description" => request with { Description = " " }, "deadline" => request with { Deadline = default },
            "questions-empty" => request with { Questions = [] }, "questions-null" => request with { Questions = null! },
            "question-blank" => request with { Questions = [new(" ")] }, "question-null" => request with { Questions = [null!] },
            "criteria-empty" => request with { Criteria = [] }, "criteria-null" => request with { Criteria = null! },
            "criteria-both" => request with { ReusableRubricId = Guid.NewGuid() },
            "rubric-empty-id" => request with { Criteria = [], ReusableRubricId = Guid.Empty },
            "criterion-null" => request with { Criteria = [null!] },
            "criterion-name" => request with { Criteria = [new(" ", "Description", 1)] },
            "criterion-long" => request with { Criteria = [new(new('x', 121), "Description", 1)] },
            "criterion-description" => request with { Criteria = [new("Name", " ", 1)] },
            "points-zero" => request with { Criteria = [new("Name", "Description", 0)] },
            "points-negative" => request with { Criteria = [new("Name", "Description", -1)] },
            "points-precision" => request with { Criteria = [new("Name", "Description", 0.001m)] },
            "points-overflow" => request with { Criteria = [new("Name", "Description", decimal.MaxValue)] },
            "points-total" => request with { Criteria = [new("One", "Description", 99_999_999.99m), new("Two", "Description", 0.01m)] },
            "materials-null" => request with { Materials = null! }, "material-null" => request with { Materials = [null!] },
            "material-invalid" => request with { Materials = [new("bad.pdf", "application/pdf", new byte[] { 1, 2, 3 })] },
            "nul-text" => request with { Title = "bad\0title" }, "invalid-unicode" => request with { Title = "bad\ud800title" },
            _ => throw new ArgumentException(scenario)
        };
        var error = await Assert.ThrowsAsync<TeacherRequestException>(() => services.GetRequiredService<IAssessments>().CreateAsync(Guid.NewGuid(), request));
        Assert.Equal(field, error.Field);
    }

    [Fact]
    public async Task Empty_identifiers_and_invalid_edit_configuration_are_actionable()
    {
        using var services = Services(); var assessments = services.GetRequiredService<IAssessments>();
        Assert.Equal("classSectionId", (await Assert.ThrowsAsync<TeacherRequestException>(() => assessments.ListAsync(Guid.Empty))).Field);
        Assert.Equal("classSectionId", (await Assert.ThrowsAsync<TeacherRequestException>(() => assessments.CreateAsync(Guid.Empty, AssessmentTestInputs.Valid()))).Field);
        Assert.Equal("assessmentId", (await Assert.ThrowsAsync<TeacherRequestException>(() => services.GetRequiredService<IAssessmentDetails>().GetAsync(Guid.Empty))).Field);
        Assert.Equal("assessmentId", (await Assert.ThrowsAsync<TeacherRequestException>(() => assessments.EditAsync(Guid.Empty, new("Description", DateTimeOffset.UtcNow)))).Field);
        Assert.Equal("Description", (await Assert.ThrowsAsync<TeacherRequestException>(() => assessments.EditAsync(Guid.NewGuid(), new(" ", DateTimeOffset.UtcNow)))).Field);
        Assert.Equal("Deadline", (await Assert.ThrowsAsync<TeacherRequestException>(() => assessments.EditAsync(Guid.NewGuid(), new("Description", default)))).Field);
    }

    [Fact]
    public async Task Cancellation_does_not_report_success_or_contact_postgres()
    {
        using var services = Services();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => services.GetRequiredService<IAssessments>()
            .CreateAsync(Guid.NewGuid(), AssessmentTestInputs.Valid(), new CancellationToken(true)));
    }
}
