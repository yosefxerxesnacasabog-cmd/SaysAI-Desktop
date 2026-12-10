using System.Text.Json.Nodes;
using SaysAI.Teacher.Application;

namespace SaysAI.EvidenceFixtures;

/// <summary>Fictional template: caller supplies assessment-owned database IDs. No database access.</summary>
public static class EvidenceFixtureFactory
{
    public static EvidencePackage Bind(Guid classId, Guid assessmentId, Guid understandingId, Guid clarityId)
    {
        Guid[] ids = [classId, assessmentId, understandingId, clarityId];
        if (ids.Any(id => id == Guid.Empty) || ids.Distinct().Count() != ids.Length)
            throw new ArgumentException("Supply four distinct, nonempty application-generated IDs.");
        string[] names = ["Amihan Reyes", "Bituin Santos", "Catalina Flores", "Dalisay Cruz", "Emilio Ramos", "Flor Mendoza",
            "Gabriel Bautista", "Hiraya Aquino", "Isagani Navarro", "Jasmin Tolentino", "Karlo Villanueva"];
        DateTimeOffset start = new(2026, 12, 1, 1, 0, 0, TimeSpan.Zero);
        var students = names.Select((name, i) => new EvidenceStudent($"fictional-student-ph-{i + 1:00}", name,
            i < 4 ? null : new EvidenceSession($"fictional-session-{assessmentId:N}-{i + 1:00}",
                i < 7 ? AttemptStatus.InProgress : AttemptStatus.Submitted, true, start.AddMinutes(i),
                i < 7 ? null : start.AddMinutes(i + 3),
                [new(1, TranscriptSpeaker.Prompt, "How does sunlight help a plant?"),
                 new(2, TranscriptSpeaker.Student, i == 4 ? "Leaves take in light. I am still thinking."
                    : "Leaves use light to make food. This supports the plant's growth.")],
                i == 4 ? [] : [new(understandingId, i < 7 ? 3m : i - 2m, "Connects light with food production."),
                    new(clarityId, i < 7 ? 2m : (i - 3m) / 2m, "Uses a short explanation in a logical order.")],
                i < 7 ? null : "Explains the role of light with varying detail.",
                i < 7 ? null : i - 2m + (i - 3m) / 2m))).ToArray();
        return new(1, classId, assessmentId, students);
    }

    public static IReadOnlyDictionary<string, string> Cases(EvidencePackage bound)
    {
        string valid = EvidencePackageParser.Serialize(bound);
        string Change(Action<JsonObject> change)
        {
            var root = JsonNode.Parse(valid)!.AsObject();
            change(root);
            return root.ToJsonString();
        }
        static JsonObject Student(JsonObject root, int index) => root["students"]![index]!.AsObject();
        static JsonObject Session(JsonObject root, int index) => Student(root, index)["session"]!.AsObject();
        Guid ForeignId()
        {
            var bytes = bound.AssessmentId.ToByteArray();
            Guid result;
            do { bytes[0]++; result = new Guid(bytes); }
            while (result == Guid.Empty || result == bound.AssessmentId || result == bound.ClassSectionId ||
                bound.Students.SelectMany(s => s.Session?.RubricScores ?? []).Any(s => s.CriterionId == result));
            return result;
        }
        return new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["valid-eleven"] = valid,
            ["identical-repeat"] = valid,
            ["forward-in-progress"] = Change(r => Session(r, 4)["conversation"]!.AsArray().Add(
                new JsonObject { ["position"] = 3, ["speaker"] = "Student", ["text"] = "The plant makes food using light." })),
            ["in-progress-to-submitted"] = Change(r =>
            {
                var s = Session(r, 5);
                s["status"] = "Submitted";
                s["submittedAt"] = "2026-12-01T01:09:00Z";
                s["aiSummary"] = "Connects sunlight to food production.";
                s["aiSuggestedPoints"] = 5;
            }),
            ["conflicting-submitted"] = Change(r => Session(r, 7)["conversation"]![1]!["text"] = "A different answer."),
            ["duplicate-student"] = Change(r => Student(r, 1)["externalStudentId"] = bound.Students[0].ExternalStudentId),
            ["duplicate-session"] = Change(r => Session(r, 5)["externalSessionId"] = bound.Students[4].Session!.ExternalSessionId),
            ["duplicate-criterion"] = Change(r => Session(r, 7)["rubricScores"]![1]!["criterionId"] =
                bound.Students[7].Session!.RubricScores[0].CriterionId.ToString()),
            ["invalid-status"] = Change(r => Session(r, 7)["status"] = "Reviewed"),
            ["invalid-timestamps"] = Change(r => Session(r, 7)["submittedAt"] = "2026-11-30T00:00:00Z"),
            ["negative-score"] = Change(r => Session(r, 7)["rubricScores"]![0]!["suggestedPoints"] = -1),
            ["excessive-precision"] = Change(r => Session(r, 7)["aiSuggestedPoints"] = 1.001m),
            ["mismatched-assessment"] = Change(r => r["assessmentId"] = ForeignId().ToString()),
            ["mismatched-criterion"] = Change(r => Session(r, 7)["rubricScores"]![0]!["criterionId"] = ForeignId().ToString()),
            ["teacher-review-injection"] = Change(r => Session(r, 7)["teacherReview"] = new JsonObject { ["finalPoints"] = 10 }),
            ["unsupported-version"] = Change(r => r["schemaVersion"] = 2),
            ["malformed"] = "{\"schemaVersion\":1,"
        };
    }
}
