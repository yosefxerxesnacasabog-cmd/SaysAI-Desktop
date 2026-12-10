using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Desktop;

// Isolated fixture for viewing the desktop without a database or teacher account.
internal sealed class PreviewTeacherData : ITeacherAccounts, IClassSections, IReusableRubrics
{
    private readonly TeacherSession session = new();
    private readonly List<ClassSectionDetails> sections =
        [new(Guid.NewGuid(), "Grade 10 - Science", "Science", "10", "PREVIEW001")];
    private readonly List<ReusableRubricDetails> rubrics =
    [
        new(Guid.NewGuid(), "Oral Science Assessment",
        [
            new("Content accuracy", "Explain the concept using accurate evidence.", 10),
            new("Clarity", "Organize the explanation so it is easy to follow.", 5)
        ])
    ];
    private readonly TeacherIdentity teacher =
        new(Guid.NewGuid(), "preview@example.test", "PREVIEW", "Samantha", null, "Cruz");
    private bool seeded;

    public PreviewTeacherData() => Assessments = new DevelopmentAssessments(session);

    public DevelopmentAssessments Assessments { get; }

    public async Task<TeacherIdentity> EnterAsync()
    {
        session.SignIn(teacher);
        if (!seeded)
        {
            await Assessments.CreateAsync(sections[0].Id, new CreateAssessment(
                "Photosynthesis",
                "Explain how plants use sunlight to make food.",
                DateTimeOffset.UtcNow.AddDays(7),
                rubrics[0].Criteria,
                [new("How does light affect photosynthesis?"), new("What is the role of chlorophyll?")],
                [new("Science review notes.txt", "text/plain", Encoding.UTF8.GetBytes("Fictional preview material."))]),
                CancellationToken.None);
            seeded = true;
        }
        return teacher;
    }

    public Task<TeacherIdentity> RegisterAsync(RegisterTeacher request, CancellationToken cancellationToken) =>
        throw new TeacherRequestException("Registration is available when you run SaysAI normally with PostgreSQL.");

    public Task<TeacherIdentity?> SignInAsync(string gmail, string password, CancellationToken cancellationToken) =>
        throw new TeacherRequestException("Use Open preview dashboard to browse without signing in.");

    public void SignOut() => session.SignOut();

    Task<IReadOnlyList<ClassSectionDetails>> IClassSections.ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ClassSectionDetails>>(sections.ToArray());

    public Task<ClassSectionDetails> CreateAsync(CreateClassSection request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(request.SectionName) || string.IsNullOrWhiteSpace(request.Subject) ||
            string.IsNullOrWhiteSpace(request.GradeLevel))
            throw new TeacherRequestException("Enter a section name, subject, and grade level.");

        var id = Guid.NewGuid();
        var section = new ClassSectionDetails(id, request.SectionName.Trim(), request.Subject.Trim(),
            request.GradeLevel.Trim(), id.ToString("N")[..10].ToUpperInvariant());
        sections.Add(section);
        return Task.FromResult(section);
    }

    Task<IReadOnlyList<ReusableRubricSummary>> IReusableRubrics.ListAsync(CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<ReusableRubricSummary>>(
            rubrics.ConvertAll(rubric => new ReusableRubricSummary(rubric.Id, rubric.Title)));

    public Task<ReusableRubricDetails> GetAsync(Guid rubricId, CancellationToken cancellationToken) =>
        Task.FromResult(rubrics.Find(rubric => rubric.Id == rubricId)
            ?? throw new TeacherRequestException("The selected rubric is unavailable."));

    public Task<ReusableRubricDetails> CreateAsync(CreateReusableRubric request, CancellationToken cancellationToken)
    {
        var rubric = new ReusableRubricDetails(Guid.NewGuid(), request.Title.Trim(), request.Criteria);
        rubrics.Add(rubric);
        return Task.FromResult(rubric);
    }
}
