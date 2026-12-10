using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SaysAI.EvidenceFixtures;
using SaysAI.Teacher.Application;
using SaysAI.Teacher.Data;

namespace SaysAI.Teacher.Tests;

internal sealed record BackendWorkflowScenario(TeacherIdentity Teacher, Guid ClassId, ReusableRubricDetails Rubric,
    AssessmentSummary Assessment, EvidencePackage Package, IReadOnlyDictionary<int, Guid> Students, Guid SubmittedSessionId)
{
    internal static async Task<BackendWorkflowScenario> CreateAsync(ServiceProvider services, PostgresFixture database, bool missingAi = false)
    {
        string unique = Guid.NewGuid().ToString("N");
        var accounts = services.GetRequiredService<ITeacherAccounts>();
        string email = $"fictional{unique}@gmail.com";
        const string password = "a strong test password";
        var teacher = await accounts.RegisterAsync(new(email, unique, "Fictional", null, "Teacher", password, password));
        Assert.Equal(teacher, await accounts.SignInAsync(email, password));
        var section = await services.GetRequiredService<IClassSections>().CreateAsync(new("Fictional review class", "Science", "10"));
        var rubric = await services.GetRequiredService<IReusableRubrics>().CreateAsync(new("Review rubric",
            [new("Understanding", "Explains the concept", 10), new("Clarity", "Organizes the answer", 5)]));
        var assessment = await services.GetRequiredService<IAssessments>().CreateAsync(section.Id, new("Oral review", "Explain light and growth.",
            new DateTimeOffset(2026, 12, 11, 9, 0, 0, TimeSpan.FromHours(8)), [], [new("How does light support growth?")],
            [new("notes.txt", "text/plain", Encoding.UTF8.GetBytes("Fictional learning material."))]) { ReusableRubricId = rubric.Id });
        var details = await services.GetRequiredService<IAssessmentDetails>().GetAsync(assessment.Id);
        var package = EvidenceFixtureFactory.Bind(section.Id, assessment.Id, details.Criteria[0].Id, details.Criteria[1].Id);
        // Keep the established fixture while isolating global student identities across disposable tests.
        package = package with { Students = package.Students.Select((s, i) => s with { ExternalStudentId = $"stage4-{unique}-{i:00}" }).ToArray() };
        if (missingAi)
        {
            var students = package.Students.ToArray(); students[7] = students[7] with { Session = students[7].Session! with
                { RubricScores = [], AiSummary = null, AiSuggestedPoints = null } }; package = package with { Students = students };
        }
        var imported = await services.GetRequiredService<IAssessmentEvidenceImport>().ImportAsync(assessment.Id, package);
        Assert.Equal(EvidenceImportStatus.Imported, imported.Status); Assert.Equal(7, imported.CreatedSessions);
        await using var context = database.NewContext();
        var external = package.Students.Select(s => s.ExternalStudentId).ToArray();
        var people = await context.Students.AsNoTracking().Where(s => external.Contains(s.ExternalId)).ToDictionaryAsync(s => s.ExternalId, s => s.Id);
        var studentIds = package.Students.Select((s, i) => (i, Id: people[s.ExternalStudentId])).ToDictionary(x => x.i, x => x.Id);
        Guid submitted = (await services.GetRequiredService<IAssessmentResultReads>().GetAsync(assessment.Id, studentIds[7])).SessionId!.Value;
        return new(teacher, section.Id, rubric, assessment, package, studentIds, submitted);
    }

    // Captures every relevant non-review value, including complete material bytes, using fresh contexts.
    internal async Task<string> EvidenceSnapshotAsync(PostgresFixture database)
    {
        await using var c = database.NewContext(); Guid id = Assessment.Id;
        return JsonSerializer.Serialize(new
        {
            Assessment = await c.Assessments.AsNoTracking().SingleAsync(a => a.Id == id),
            Students = await (from e in c.Enrollments.AsNoTracking() join s in c.Students.AsNoTracking() on e.StudentId equals s.Id
                              where e.ClassSectionId == ClassId orderby s.Id select s).ToArrayAsync(),
            Enrollment = await c.Enrollments.AsNoTracking().Where(e => e.ClassSectionId == ClassId).OrderBy(e => e.StudentId).ToArrayAsync(),
            Questions = await c.AssessmentQuestions.AsNoTracking().Where(q => q.AssessmentId == id).OrderBy(q => q.Position).ToArrayAsync(),
            Criteria = await c.RubricCriteria.AsNoTracking().Where(r => r.AssessmentId == id).OrderBy(r => r.Position).ToArrayAsync(),
            Materials = await c.LearningMaterials.AsNoTracking().Where(m => m.AssessmentId == id).OrderBy(m => m.Id).ToArrayAsync(),
            Sessions = await c.AssessmentSessions.AsNoTracking().Where(s => s.AssessmentId == id).OrderBy(s => s.Id).ToArrayAsync(),
            Turns = await c.TranscriptEntries.AsNoTracking().Where(t => c.AssessmentSessions.Any(s => s.Id == t.SessionId && s.AssessmentId == id)).OrderBy(t => t.SessionId).ThenBy(t => t.Position).ToArrayAsync(),
            Scores = await c.SessionRubricScores.AsNoTracking().Where(s => s.AssessmentId == id).OrderBy(s => s.SessionId).ThenBy(s => s.CriterionId).ToArrayAsync()
        });
    }
}
