using System.Text.Json.Nodes;
using SaysAI.EvidenceFixtures;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Tests;

public sealed class EvidenceContractTests
{
    internal static EvidencePackage Package() => EvidenceFixtureFactory.Bind(
        Guid.Parse("10000000-0000-0000-0000-000000000001"), Guid.Parse("20000000-0000-0000-0000-000000000002"),
        Guid.Parse("30000000-0000-0000-0000-000000000003"), Guid.Parse("40000000-0000-0000-0000-000000000004"));

    private static JsonObject Root() => JsonNode.Parse(EvidencePackageParser.Serialize(Package()))!.AsObject();
    private static JsonObject Session(JsonObject root) => root["students"]![7]!["session"]!.AsObject();

    [Fact]
    public void Round_trip_uses_camel_case_enum_strings_and_null_sessions()
    {
        string json = EvidencePackageParser.Serialize(Package());
        Assert.Contains("\"schemaVersion\":1", json);
        Assert.Contains("\"status\":\"InProgress\"", json);
        Assert.Contains("\"status\":\"Submitted\"", json);
        Assert.Contains("\"speaker\":\"Prompt\"", json);
        Assert.Contains("\"speaker\":\"Student\"", json);
        var parsed = EvidencePackageParser.Parse(json);
        Assert.True(parsed.IsValid);
        Assert.Null(parsed.Package!.Students[0].Session);
        Assert.Equal(json, EvidencePackageParser.Serialize(parsed.Package));
    }

    [Theory]
    [InlineData("NotAttempted")]
    [InlineData("Reviewed")]
    [InlineData("submitted")]
    [InlineData("2")]
    [InlineData("unknown")]
    public void Rejects_invalid_session_status_strings(string status)
    {
        var root = Root(); Session(root)["status"] = status;
        AssertRejected(root);
    }

    [Theory]
    [InlineData("status", 2)]
    [InlineData("status", 99)]
    public void Rejects_numeric_enums(string field, int value)
    {
        var root = Root(); Session(root)[field] = value;
        AssertRejected(root);
    }

    [Theory]
    [InlineData("Teacher")]
    [InlineData("student")]
    [InlineData("1")]
    public void Rejects_unknown_speakers(string speaker)
    {
        var root = Root(); Session(root)["conversation"]![0]!["speaker"] = speaker;
        AssertRejected(root);
    }

    [Theory]
    [InlineData("schemaVersion")]
    [InlineData("classSectionId")]
    [InlineData("assessmentId")]
    [InlineData("students")]
    public void Requires_root_fields(string field)
    {
        var root = Root(); root.Remove(field); AssertRejected(root);
    }

    [Theory]
    [InlineData("externalSessionId")]
    [InlineData("status")]
    [InlineData("hasSavedAnswers")]
    [InlineData("startedAt")]
    [InlineData("submittedAt")]
    [InlineData("conversation")]
    [InlineData("rubricScores")]
    [InlineData("aiSummary")]
    [InlineData("aiSuggestedPoints")]
    public void Requires_all_session_fields_even_nullable_fields(string field)
    {
        var root = Root(); Session(root).Remove(field); AssertRejected(root);
    }

    [Theory]
    [InlineData("externalStudentId")]
    [InlineData("displayName")]
    [InlineData("session")]
    public void Requires_student_fields(string field)
    {
        var root = Root(); root["students"]![0]!.AsObject().Remove(field); AssertRejected(root);
    }

    [Theory]
    [InlineData("conversation", "position")]
    [InlineData("conversation", "speaker")]
    [InlineData("conversation", "text")]
    [InlineData("rubricScores", "criterionId")]
    [InlineData("rubricScores", "suggestedPoints")]
    [InlineData("rubricScores", "evidence")]
    public void Requires_nested_evidence_fields_without_valid_defaults(string array, string field)
    {
        var root = Root(); Session(root)[array]![0]!.AsObject().Remove(field); AssertRejected(root);
    }

    [Fact]
    public void Rejects_null_records_and_invalid_criterion_references()
    {
        var root = Root(); root["students"]![0] = null;
        Session(root)["conversation"]![0] = null;
        Session(root)["rubricScores"]![0] = null;
        Session(root)["rubricScores"]![1]!["criterionId"] = Guid.Empty.ToString();
        var result = EvidencePackageParser.Parse(root.ToJsonString());
        Assert.False(result.IsValid); Assert.Equal(4, result.Errors.Count);
    }

    [Theory]
    [InlineData("classSectionId", "00000000-0000-0000-0000-000000000000")]
    [InlineData("assessmentId", "bad-uuid")]
    [InlineData("assessmentId", "00000000-0000-0000-0000-000000000000")]
    public void Rejects_bad_root_references(string field, string value)
    {
        var root = Root(); root[field] = value; AssertRejected(root);
    }

    [Fact]
    public void Checks_lengths_blank_ids_names_and_nullable_arrays_without_throwing()
    {
        var root = Root();
        root["students"]![0]!["externalStudentId"] = new string('x', 121);
        root["students"]![1]!["displayName"] = new string('x', 161);
        root["students"]![2]!["externalStudentId"] = " ";
        root["students"]![3]!["displayName"] = null;
        Session(root)["externalSessionId"] = new string('x', 121);
        Session(root)["conversation"] = null;
        Session(root)["rubricScores"] = null;
        var result = EvidencePackageParser.Parse(root.ToJsonString());
        Assert.False(result.IsValid);
        Assert.Equal(7, result.Errors.Count);
        Assert.All(result.Errors, e => Assert.StartsWith("$.students[", e.Path));
    }

    [Theory]
    [InlineData("2026-12-01T01:07:00")]
    [InlineData("2026-12-01")]
    [InlineData("2026-02-30T01:07:00Z")]
    [InlineData("2026-12-01T01:07:00.12345678Z")]
    public void Requires_precise_timezone_aware_iso_timestamps(string value)
    {
        var root = Root(); Session(root)["startedAt"] = value; AssertRejected(root);
    }

    [Fact]
    public void Normalizes_offsets_and_allows_equal_submission_time()
    {
        var root = Root();
        Session(root)["startedAt"] = "2026-12-01T09:07:00+08:00";
        Session(root)["submittedAt"] = "2026-12-01T01:07:00Z";
        var result = EvidencePackageParser.Parse(root.ToJsonString());
        Assert.True(result.IsValid);
        var session = result.Package!.Students[7].Session!;
        Assert.Equal(TimeSpan.Zero, session.StartedAt.Offset);
        Assert.Equal(session.StartedAt, session.SubmittedAt);
    }

    [Fact]
    public void Submitted_requires_timestamp_but_missing_ai_evidence_is_structurally_valid()
    {
        var root = Root(); var s = Session(root);
        s["rubricScores"] = new JsonArray(); s["aiSummary"] = null; s["aiSuggestedPoints"] = null;
        Assert.True(EvidencePackageParser.Parse(root.ToJsonString()).IsValid);
        s["submittedAt"] = null; AssertRejected(root);
    }

    [Fact]
    public void In_progress_cannot_have_submission_time()
    {
        var root = Root(); Session(root)["status"] = "InProgress"; AssertRejected(root);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(1)]
    public void Rejects_nonpositive_or_duplicate_turn_positions(int position)
    {
        var root = Root(); Session(root)["conversation"]![1]!["position"] = position; AssertRejected(root);
    }

    [Fact]
    public void Saved_answer_indicator_must_match_student_turns_in_both_directions()
    {
        var root = Root(); Session(root)["hasSavedAnswers"] = false; AssertRejected(root);
        Session(root)["hasSavedAnswers"] = true; Session(root)["conversation"] = new JsonArray(); AssertRejected(root);
        Session(root)["hasSavedAnswers"] = false;
        Assert.True(EvidencePackageParser.Parse(root.ToJsonString()).IsValid);
    }

    [Theory]
    [InlineData("-0.01", false)]
    [InlineData("0", true)]
    [InlineData("99999999.99", true)]
    [InlineData("100000000", false)]
    [InlineData("0.001", false)]
    [InlineData("1.2300", true)]
    [InlineData("123e-2", true)]
    [InlineData("1e-29", false)]
    [InlineData("1.00000000000000000000000000001", false)]
    public void Checks_exact_numeric_value_without_rounding(string number, bool valid)
    {
        string json = EvidencePackageParser.Serialize(Package()).Replace("\"aiSuggestedPoints\":7", "\"aiSuggestedPoints\":" + number);
        Assert.Equal(valid, EvidencePackageParser.Parse(json).IsValid);
    }

    [Theory]
    [InlineData("teacherId")]
    [InlineData("teacherReview")]
    [InlineData("finalPoints")]
    [InlineData("feedback")]
    [InlineData("unexpected")]
    public void Unknown_or_teacher_fields_are_rejected_at_every_object_level(string field)
    {
        foreach (int level in Enumerable.Range(0, 5))
        {
            var root = Root();
            JsonObject target = level switch
            {
                0 => root, 1 => root["students"]![7]!.AsObject(), 2 => Session(root),
                3 => Session(root)["conversation"]![0]!.AsObject(),
                _ => Session(root)["rubricScores"]![0]!.AsObject()
            };
            target[field] = "injected"; AssertRejected(root);
        }
    }

    [Theory]
    [InlineData("\"schemaVersion\":1,\"schemaVersion\":1")]
    [InlineData("\"schemaVersion\":1,\"SchemaVersion\":1")]
    [InlineData("\"schemaVersion\":1,\"schema\\u0056ersion\":1")]
    public void Rejects_duplicate_and_ambiguous_json_properties(string replacement)
    {
        string json = EvidencePackageParser.Serialize(Package()).Replace("\"schemaVersion\":1", replacement);
        var result = EvidencePackageParser.Parse(json);
        Assert.False(result.IsValid);
        Assert.Contains(result.Errors, e => e.Code == "duplicateProperty");
    }

    [Fact]
    public void Validator_also_rejects_invalid_directly_constructed_dtos()
    {
        var package = Package(); var students = package.Students.ToArray();
        students[7] = students[7] with { Session = students[7].Session! with { Status = (AttemptStatus)99,
            Conversation = [new(1, (TranscriptSpeaker)99, " ")], AiSuggestedPoints = -1 } };
        Assert.Contains(EvidencePackageValidator.Validate(package with { Students = students }), e => e.Path.EndsWith("status"));
        Assert.Throws<ArgumentException>(() => EvidencePackageParser.Serialize(package with { Students = students }));
    }

    [Fact]
    public void Assessment_extensions_preserve_constructor_and_enforce_exclusive_selection()
    {
        CreateAssessment original = new("Plants", "Explain growth", DateTimeOffset.UtcNow,
            [new("Clarity", "Clear explanation", 5.25m)], [], []);
        AssessmentLimits.ValidateRubricSelection(original);
        AssessmentLimits.ValidateRubricSelection(original with { Criteria = [], ReusableRubricId = Guid.NewGuid() });
        Assert.Throws<TeacherRequestException>(() => AssessmentLimits.ValidateRubricSelection(original with { ReusableRubricId = Guid.NewGuid() }));
        Assert.Throws<TeacherRequestException>(() => AssessmentLimits.ValidateRubricSelection(original with { Criteria = [] }));
        Assert.Throws<TeacherRequestException>(() => AssessmentLimits.ValidateRubricSelection(original with { ReusableRubricId = Guid.Empty }));
        Assert.Equal(10_485_760, AssessmentLimits.MaximumMaterialBytes);
        Assert.Equal(52_428_800, AssessmentLimits.MaximumAggregateMaterialBytes);
        Assert.All(new[] { "x.pdf", "x.DOCX", "x.pptx", "x.txt" }, name => Assert.True(AssessmentLimits.IsSupportedMaterial(name)));
        Assert.False(AssessmentLimits.IsSupportedMaterial("x.exe"));
    }

    private static void AssertRejected(JsonObject root)
    {
        var result = EvidencePackageParser.Parse(root.ToJsonString());
        Assert.False(result.IsValid); Assert.Null(result.Package);
        Assert.NotEmpty(result.Errors);
        Assert.All(result.Errors, e => { Assert.StartsWith("$", e.Path); Assert.NotEmpty(e.Message); });
    }
}
