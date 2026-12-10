using SaysAI.EvidenceFixtures;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Tests;

public sealed class EvidenceFixtureTests
{
    [Fact]
    public void Acceptance_template_has_exactly_eleven_fictional_students_in_4_3_4_distribution()
    {
        var package = EvidenceContractTests.Package();
        Assert.Equal(11, package.Students.Count);
        Assert.Equal(4, package.Students.Count(s => s.Session is null));
        Assert.Equal(3, package.Students.Count(s => s.Session?.Status == AttemptStatus.InProgress));
        Assert.Equal(4, package.Students.Count(s => s.Session?.Status == AttemptStatus.Submitted));
        Assert.Equal(11, package.Students.Select(s => s.ExternalStudentId).Distinct().Count());
        Assert.Equal(7, package.Students.Where(s => s.Session is not null).Select(s => s.Session!.ExternalSessionId).Distinct().Count());
        Assert.All(package.Students, s => Assert.StartsWith("fictional-student-", s.ExternalStudentId));
        var partial = package.Students[4].Session!;
        Assert.Empty(partial.RubricScores); Assert.Null(partial.AiSummary); Assert.Null(partial.AiSuggestedPoints);
        Assert.Equal(4, package.Students.Skip(7).Select(s => s.Session!.AiSuggestedPoints).Distinct().Count());
        Assert.Equal(10, AssessmentRosterPage.PageSize);
        Assert.Equal(10, package.Students.Take(AssessmentRosterPage.PageSize).Count());
        Assert.Single(package.Students.Skip(AssessmentRosterPage.PageSize));
    }

    [Fact]
    public void Binding_uses_supplied_ids_and_rejects_empty_or_ambiguous_ids()
    {
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        var package = EvidenceFixtureFactory.Bind(ids[0], ids[1], ids[2], ids[3]);
        Assert.Equal(ids[0], package.ClassSectionId); Assert.Equal(ids[1], package.AssessmentId);
        Assert.All(package.Students.SelectMany(s => s.Session?.RubricScores ?? []), score => Assert.Contains(score.CriterionId, ids.Skip(2)));
        Assert.Throws<ArgumentException>(() => EvidenceFixtureFactory.Bind(Guid.Empty, ids[1], ids[2], ids[3]));
        Assert.Throws<ArgumentException>(() => EvidenceFixtureFactory.Bind(ids[0], ids[1], ids[2], ids[2]));
        Assert.Equal(EvidencePackageParser.Serialize(package), EvidencePackageParser.Serialize(EvidenceFixtureFactory.Bind(ids[0], ids[1], ids[2], ids[3])));
    }

    [Fact]
    public void Every_fixture_has_the_expected_structural_result_without_claiming_database_acceptance()
    {
        var cases = EvidenceFixtureFactory.Cases(EvidenceContractTests.Package());
        string[] structurallyValid = ["valid-eleven", "identical-repeat", "forward-in-progress", "in-progress-to-submitted",
            "conflicting-submitted", "mismatched-assessment", "mismatched-criterion"];
        Assert.Equal(17, cases.Count);
        foreach (var (name, json) in cases)
            Assert.Equal(structurallyValid.Contains(name), EvidencePackageParser.Parse(json).IsValid);
        Assert.Equal(cases["valid-eleven"], cases["identical-repeat"]);
        var updated = EvidencePackageParser.Parse(cases["forward-in-progress"]).Package!.Students[4].Session!;
        Assert.Equal(AttemptStatus.InProgress, updated.Status); Assert.Equal(3, updated.Conversation.Count);
        var submitted = EvidencePackageParser.Parse(cases["in-progress-to-submitted"]).Package!.Students[5].Session!;
        Assert.Equal(AttemptStatus.Submitted, submitted.Status); Assert.NotNull(submitted.SubmittedAt);
    }
}
