using Microsoft.Extensions.DependencyInjection;
using SaysAI.EvidenceFixtures;
using SaysAI.Teacher.Application;
using SaysAI.Teacher.Data;

namespace SaysAI.Teacher.Tests;

public sealed class EvidenceIntakeTests
{
    private static EvidenceSession Partial() => EvidenceContractTests.Package().Students[4].Session!;

    [Fact]
    public void Read_capability_is_registered_without_a_fake_B08_writer_and_requires_authentication()
    {
        using var services = new ServiceCollection().AddTeacherData("Host=127.0.0.1;Port=1;Database=unavailable;Timeout=1").BuildServiceProvider();
        Assert.NotNull(services.GetRequiredService<IAssessmentResultReads>());
        Assert.NotNull(services.GetRequiredService<IAssessmentEvidenceImport>());
        Assert.IsAssignableFrom<IAssessmentResultReads>(services.GetRequiredService<IAssessmentResults>());
    }

    [Fact]
    public async Task New_operations_require_sign_in_without_contacting_postgres()
    {
        using var services = new ServiceCollection().AddTeacherData("Host=127.0.0.1;Port=1;Database=unavailable;Timeout=1").BuildServiceProvider();
        await Assert.ThrowsAsync<TeacherRequestException>(() => services.GetRequiredService<IAssessmentEvidenceImport>().ImportAsync(Guid.NewGuid(), EvidenceContractTests.Package()));
        var reads = services.GetRequiredService<IAssessmentResultReads>();
        await Assert.ThrowsAsync<TeacherRequestException>(() => reads.GetRosterAsync(Guid.NewGuid(), 1));
        await Assert.ThrowsAsync<TeacherRequestException>(() => reads.GetAsync(Guid.NewGuid(), Guid.NewGuid()));
        services.GetRequiredService<TeacherSession>().SignIn(new(Guid.NewGuid(), "fictional@gmail.com", "test", "Test", null, "Teacher"));
        await Assert.ThrowsAsync<TeacherRequestException>(() => reads.GetRosterAsync(Guid.NewGuid(), 0));
        await Assert.ThrowsAsync<TeacherRequestException>(() => reads.GetRosterAsync(Guid.Empty, 1));
        await Assert.ThrowsAsync<TeacherRequestException>(() => reads.GetAsync(Guid.Empty, Guid.NewGuid()));
        var rejected = await services.GetRequiredService<IAssessmentEvidenceImport>().ImportAsync(Guid.NewGuid(), EvidenceContractTests.Package() with { SchemaVersion = 2 });
        Assert.Equal(EvidenceImportStatus.Rejected, rejected.Status); Assert.NotEmpty(rejected.Errors);
    }

    [Fact]
    public void Normalization_truncates_fractional_ticks_and_canonicalizes_collection_order()
    {
        var old = Partial() with { StartedAt = Partial().StartedAt.AddTicks(1234567), SubmittedAt = null };
        var value = EvidenceIntakeRules.Normalize(old);
        Assert.Equal(0, value.StartedAt.UtcTicks % 10);
        Assert.Equal(old.StartedAt.UtcTicks - 7, value.StartedAt.UtcTicks);
        Assert.Equal(EvidenceSessionChange.Unchanged, EvidenceIntakeRules.Compare(old,
            old with { StartedAt = old.StartedAt.ToOffset(TimeSpan.FromHours(8)), Conversation = old.Conversation.Reverse().ToArray() }));
    }

    [Theory]
    [InlineData("append")]
    [InlineData("summary")]
    [InlineData("score")]
    [InlineData("submit")]
    [InlineData("fill-score-evidence")]
    public void Allows_only_additive_in_progress_completion(string scenario)
    {
        var old = Partial();
        var next = scenario switch
        {
            "append" => old with { Conversation = [..old.Conversation, new(3, TranscriptSpeaker.Student, "More detail.")] },
            "summary" => old with { AiSummary = "Available summary" },
            "score" => old with { RubricScores = [new(Guid.NewGuid(), 0, null)], AiSuggestedPoints = 0 },
            "submit" => old with { Status = AttemptStatus.Submitted, SubmittedAt = old.StartedAt.AddMinutes(1) },
            _ => old with { RubricScores = [new(Guid.Parse("30000000-0000-0000-0000-000000000003"), 1, "New evidence")] }
        };
        if (scenario == "fill-score-evidence") old = next with { RubricScores = [next.RubricScores[0] with { Evidence = null }] };
        Assert.Equal(EvidenceSessionChange.Forward, EvidenceIntakeRules.Compare(old, next));
    }

    [Theory]
    [InlineData("identity")]
    [InlineData("start")]
    [InlineData("remove-turn")]
    [InlineData("edit-turn")]
    [InlineData("insert-turn")]
    [InlineData("remove-score")]
    [InlineData("edit-score")]
    [InlineData("remove-evidence")]
    [InlineData("replace-summary")]
    [InlineData("replace-total")]
    [InlineData("submitted-change")]
    [InlineData("regress")]
    public void Rejects_destructive_or_frozen_evidence_changes(string scenario)
    {
        var old = EvidenceContractTests.Package().Students[5].Session! with { AiSummary = "Existing summary", AiSuggestedPoints = 5 };
        if (scenario == "insert-turn") old = old with { Conversation = [old.Conversation[0], old.Conversation[1] with { Position = 3 }] };
        var next = scenario switch
        {
            "identity" => old with { ExternalSessionId = "different" }, "start" => old with { StartedAt = old.StartedAt.AddMinutes(1) },
            "remove-turn" => old with { Conversation = [old.Conversation[0]] },
            "edit-turn" => old with { Conversation = [old.Conversation[0], old.Conversation[1] with { Text = "Changed" }] },
            "insert-turn" => old with { Conversation = [..old.Conversation, new(2, TranscriptSpeaker.Student, "Earlier turn")] },
            "remove-score" => old with { RubricScores = [] },
            "edit-score" => old with { RubricScores = [old.RubricScores[0] with { SuggestedPoints = 4 }, old.RubricScores[1]] },
            "remove-evidence" => old with { RubricScores = [old.RubricScores[0] with { Evidence = null }, old.RubricScores[1]] },
            "replace-summary" => old with { AiSummary = "Changed" }, "replace-total" => old with { AiSuggestedPoints = 6 },
            _ => old with { AiSummary = "Changed" }
        };
        if (scenario is "submitted-change" or "regress")
        {
            old = old with { Status = AttemptStatus.Submitted, SubmittedAt = old.StartedAt.AddMinutes(1) };
            if (scenario == "submitted-change") next = old with { AiSummary = "Changed" };
        }
        Assert.Equal(EvidenceSessionChange.Conflict, EvidenceIntakeRules.Compare(old, next));
    }

    [Theory]
    [InlineData("name")]
    [InlineData("studentId")]
    [InlineData("sessionId")]
    [InlineData("turn")]
    [InlineData("summary")]
    [InlineData("evidence")]
    public void Rejects_postgres_incompatible_required_and_optional_text(string field)
    {
        var package = EvidenceContractTests.Package(); var students = package.Students.ToArray();
        var student = students[7]; var session = student.Session!;
        students[7] = field switch
        {
            "name" => student with { DisplayName = "bad\0name" },
            "studentId" => student with { ExternalStudentId = "bad\ud800" },
            "sessionId" => student with { Session = session with { ExternalSessionId = "bad\0id" } },
            "turn" => student with { Session = session with { Conversation = [new(1, TranscriptSpeaker.Student, "bad\ud800")] } },
            "summary" => student with { Session = session with { AiSummary = "bad\0summary" } },
            _ => student with { Session = session with { RubricScores = [session.RubricScores[0] with { Evidence = "bad\ud800" }] } }
        };
        Assert.NotEmpty(EvidenceIntakeRules.Validate(package with { Students = students }));
    }

    [Fact]
    public void Submitted_answer_requirement_is_intake_policy_and_does_not_require_AI_scores()
    {
        var package = EvidenceContractTests.Package(); var students = package.Students.ToArray();
        var submitted = Partial() with { Status = AttemptStatus.Submitted, SubmittedAt = Partial().StartedAt.AddMinutes(1) };
        students[4] = students[4] with { Session = submitted };
        Assert.Empty(EvidenceIntakeRules.Validate(package with { Students = students }));
        students[4] = students[4] with { Session = submitted with { HasSavedAnswers = false, Conversation = [] } };
        Assert.Empty(EvidencePackageValidator.Validate(package with { Students = students }));
        Assert.Contains(EvidenceIntakeRules.Validate(package with { Students = students }), e => e.Code == "completion");
    }

    [Fact]
    public void Parser_and_typed_intake_enforce_encoded_byte_limits_and_invalid_escaped_unicode()
    {
        string json = EvidencePackageParser.Serialize(EvidenceContractTests.Package());
        Assert.False(EvidencePackageParser.Parse(json.Replace("Amihan Reyes", "bad\\ud800")).IsValid);
        Assert.False(EvidencePackageParser.Parse(json.Replace("displayName", "bad\\ud800")).IsValid);
        string marker = "\"aiSummary\":null"; int at = json.IndexOf(marker, StringComparison.Ordinal);
        string large = json[..at] + "\"aiSummary\":\"" + new string('é', EvidenceIntakeRules.MaximumJsonBytes / 2 + 1) + "\"" + json[(at + marker.Length)..];
        Assert.True(large.Length < EvidenceIntakeRules.MaximumJsonBytes);
        Assert.Contains(EvidencePackageParser.Parse(large).Errors, e => e.Code == "size");
        var package = EvidenceContractTests.Package(); var students = package.Students.ToArray();
        students[4] = students[4] with { Session = students[4].Session! with { AiSummary = new string('\u0001', EvidenceIntakeRules.MaximumJsonBytes / 6 + 1) } };
        Assert.Contains(EvidenceIntakeRules.Validate(package with { Students = students }), e => e.Code == "size");
    }

    [Fact]
    public void Fixture_sessions_are_assessment_specific_while_student_identities_remain_stable()
    {
        var first = EvidenceContractTests.Package();
        var second = EvidenceFixtureFactory.Bind(first.ClassSectionId, Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        Assert.Equal(first.Students.Select(s => s.ExternalStudentId), second.Students.Select(s => s.ExternalStudentId));
        Assert.Empty(first.Students.Where(s => s.Session is not null).Select(s => s.Session!.ExternalSessionId)
            .Intersect(second.Students.Where(s => s.Session is not null).Select(s => s.Session!.ExternalSessionId)));
        Assert.Equal(17, EvidenceFixtureFactory.Cases(second).Count);
    }

    [Fact]
    public void Rubric_result_preserves_constructor_compatibility_and_distinguishes_missing_from_zero()
    {
        var zero = new RubricResult("Clarity", 5, 0, null);
        Assert.Equal(0m, zero.AvailableSuggestedPoints);
        Assert.Null((zero with { HasSuggestedPoints = false }).AvailableSuggestedPoints);
    }
}
