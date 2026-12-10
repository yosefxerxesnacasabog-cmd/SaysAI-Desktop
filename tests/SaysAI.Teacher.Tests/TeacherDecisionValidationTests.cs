using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using SaysAI.Teacher.Application;
using SaysAI.Teacher.Data;

namespace SaysAI.Teacher.Tests;

public sealed class TeacherDecisionValidationTests
{
    private static ServiceProvider Services(bool signedIn = true)
    {
        var services = new ServiceCollection().AddTeacherData("Host=127.0.0.1;Port=1;Database=unavailable;Timeout=1").BuildServiceProvider();
        if (signedIn) services.GetRequiredService<TeacherSession>().SignIn(new(Guid.NewGuid(), "fictional@gmail.com", "test", "Fictional", null, "Teacher"));
        return services;
    }

    [Fact]
    public void Complete_and_read_interfaces_resolve_with_existing_transient_and_session_lifetimes()
    {
        var registrations = new ServiceCollection().AddTeacherData("Host=127.0.0.1;Port=1;Database=unavailable;Timeout=1");
        Assert.Equal(ServiceLifetime.Transient, Assert.Single(registrations, r => r.ServiceType == typeof(IAssessmentResults)).Lifetime);
        Assert.Equal(ServiceLifetime.Transient, Assert.Single(registrations, r => r.ServiceType == typeof(IAssessmentResultReads)).Lifetime);
        using var provider = registrations.BuildServiceProvider();
        Assert.IsAssignableFrom<IAssessmentResultReads>(provider.GetRequiredService<IAssessmentResults>());
        Assert.NotNull(provider.GetRequiredService<IAssessmentResultReads>());
        Assert.Same(provider.GetRequiredService<TeacherSession>(), provider.GetRequiredService<TeacherSession>());
    }

    [Fact]
    public async Task Authentication_empty_identifier_null_request_and_cancellation_fail_without_postgres()
    {
        using var services = Services(signedIn: false); var results = services.GetRequiredService<IAssessmentResults>();
        await Assert.ThrowsAsync<TeacherRequestException>(() => results.SaveDecisionAsync(Guid.NewGuid(), new(1, null)));
        services.GetRequiredService<TeacherSession>().SignIn(new(Guid.NewGuid(), "fictional@gmail.com", "test", "Fictional", null, "Teacher"));
        Assert.Equal("sessionId", (await Assert.ThrowsAsync<TeacherRequestException>(() => results.SaveDecisionAsync(Guid.Empty, new(1, null)))).Field);
        Assert.Equal("request", (await Assert.ThrowsAsync<TeacherRequestException>(() => results.SaveDecisionAsync(Guid.NewGuid(), null!))).Field);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => results.SaveDecisionAsync(Guid.NewGuid(), new(1, null), new CancellationToken(true)));
    }

    [Theory]
    [InlineData("-0.01")]
    [InlineData("0.001")]
    [InlineData("100000000")]
    [InlineData("79228162514264337593543950335")]
    public async Task Invalid_final_points_are_rejected_before_database_access_without_rounding(string value)
    {
        using var services = Services(); decimal points = decimal.Parse(value, CultureInfo.InvariantCulture);
        var request = new SaveTeacherDecision(points, null);
        var error = await Assert.ThrowsAsync<TeacherRequestException>(() => services.GetRequiredService<IAssessmentResults>().SaveDecisionAsync(Guid.NewGuid(), request));
        Assert.Equal("FinalPoints", error.Field); Assert.Equal(points, request.FinalPoints);
    }

    [Theory]
    [InlineData("NUL")]
    [InlineData("surrogate")]
    public async Task Invalid_feedback_text_has_an_actionable_field_without_database_access(string kind)
    {
        using var services = Services();
        string text = kind == "NUL" ? "bad\0feedback" : "bad\ud800feedback";
        var error = await Assert.ThrowsAsync<TeacherRequestException>(() => services.GetRequiredService<IAssessmentResults>().SaveDecisionAsync(Guid.NewGuid(), new(1, text)));
        Assert.Equal("Feedback", error.Field);
    }
}
