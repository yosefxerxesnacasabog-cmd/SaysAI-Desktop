using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using SaysAI.Teacher.Application;
using SaysAI.Teacher.Data;

namespace SaysAI.Teacher.Tests;

public sealed class TeacherServiceTests
{
    [Theory]
    [InlineData("teacher@example.org", "a strong password", "Gmail")]
    [InlineData("teacher@gmail.com", "different password", "ConfirmPassword")]
    public async Task Registration_validates_inputs_before_contacting_database(string email, string confirmation, string field)
    {
        using var services = new ServiceCollection()
            .AddTeacherData("Host=127.0.0.1;Port=1;Database=unavailable;Timeout=1")
            .BuildServiceProvider();
        var accounts = services.GetRequiredService<ITeacherAccounts>();

        var error = await Assert.ThrowsAsync<TeacherRequestException>(() => accounts.RegisterAsync(new(
            email, "0001", "Test", null, "Teacher", "a strong password", confirmation)));

        Assert.Equal(field, error.Field);
    }

    [Fact]
    public async Task Section_operations_require_a_signed_in_teacher()
    {
        using var services = new ServiceCollection()
            .AddTeacherData("Host=127.0.0.1;Port=1;Database=unavailable;Timeout=1")
            .BuildServiceProvider();
        var sections = services.GetRequiredService<IClassSections>();

        await Assert.ThrowsAsync<TeacherRequestException>(() => sections.ListAsync());
        await Assert.ThrowsAsync<TeacherRequestException>(() => sections.CreateAsync(new("A", "Science", "10")));
    }

    [Fact]
    public async Task Rubric_creation_rejects_empty_criteria_and_precision_loss_before_accessing_postgres()
    {
        using var services = new ServiceCollection()
            .AddTeacherData("Host=127.0.0.1;Port=1;Database=unavailable;Timeout=1")
            .BuildServiceProvider();
        var rubrics = services.GetRequiredService<IReusableRubrics>();
        await Assert.ThrowsAsync<TeacherRequestException>(() => rubrics.ListAsync());
        await Assert.ThrowsAsync<TeacherRequestException>(() => rubrics.GetAsync(Guid.NewGuid()));
        await Assert.ThrowsAsync<TeacherRequestException>(() => rubrics.CreateAsync(new("Oral review", [])));

        services.GetRequiredService<TeacherSession>().SignIn(
            new TeacherIdentity(Guid.NewGuid(), "teacher@gmail.com", "0001", "Test", null, "Teacher"));

        var empty = await Assert.ThrowsAsync<TeacherRequestException>(() => rubrics.CreateAsync(new("Oral review", [])));
        Assert.Equal("Criteria", empty.Field);
        var precision = await Assert.ThrowsAsync<TeacherRequestException>(() => rubrics.CreateAsync(
            new("Oral review", [new("Clarity", "Explains the idea", 0.001m)])));
        Assert.Equal("Criteria[0].MaxPoints", precision.Field);
    }
}

public sealed class TeacherPostgresTests(PostgresFixture database) : IClassFixture<PostgresFixture>
{
    private const string TestPassword = "a strong test password";

    [PostgresFact]
    public async Task Teacher_account_persists_verified_credentials_and_rejects_duplicates()
    {
        using var services = database.NewServices();
        var accounts = services.GetRequiredService<ITeacherAccounts>();
        RegisterTeacher request = NewTeacher();

        TeacherIdentity teacher = await accounts.RegisterAsync(request);
        Assert.StartsWith("00", teacher.TeacherIdNumber);
        Assert.Null(await accounts.SignInAsync(request.Gmail, "incorrect password"));

        using var freshServices = database.NewServices();
        var freshAccounts = freshServices.GetRequiredService<ITeacherAccounts>();
        var signedIn = await freshAccounts.SignInAsync(request.Gmail.ToUpperInvariant(), TestPassword);
        Assert.Equal(teacher, signedIn);
        Assert.Equal(teacher, freshServices.GetRequiredService<TeacherSession>().Current);
        freshAccounts.SignOut();
        Assert.Null(freshServices.GetRequiredService<TeacherSession>().Current);

        await using var context = database.NewContext();
        TeacherAccount stored = await context.Teachers.SingleAsync(x => x.Id == teacher.Id);
        Assert.NotEqual(TestPassword, stored.PasswordHash);
        Assert.NotEmpty(stored.PasswordHash);

        var duplicateId = await Assert.ThrowsAsync<TeacherRequestException>(() => accounts.RegisterAsync(
            NewTeacher() with { TeacherIdNumber = teacher.TeacherIdNumber }));
        Assert.Equal(nameof(RegisterTeacher.TeacherIdNumber), duplicateId.Field);

        var duplicateEmail = await Assert.ThrowsAsync<TeacherRequestException>(() => accounts.RegisterAsync(
            NewTeacher() with { Gmail = request.Gmail.ToUpperInvariant() }));
        Assert.Equal(nameof(RegisterTeacher.Gmail), duplicateEmail.Field);
    }

    [PostgresFact]
    public async Task Class_sections_persist_and_are_visible_only_to_their_owner()
    {
        using var first = database.NewServices();
        using var second = database.NewServices();
        await RegisterAndSignIn(first);
        await RegisterAndSignIn(second);

        var firstSections = first.GetRequiredService<IClassSections>();
        var secondSections = second.GetRequiredService<IClassSections>();
        var owned = await firstSections.CreateAsync(new("10-A", "Science", "Grade 10"));
        var other = await secondSections.CreateAsync(new("10-A", "English", "Grade 10"));

        Assert.Equal(owned, Assert.Single(await firstSections.ListAsync()));
        Assert.Equal(other, Assert.Single(await secondSections.ListAsync()));
        Assert.NotEqual(owned.InviteCode, other.InviteCode);
        Assert.Matches("^[A-Z2-9]{10}$", owned.InviteCode);
    }

    [PostgresFact]
    public async Task Reusable_rubric_persists_in_order_and_is_private_to_its_teacher()
    {
        using var original = database.NewServices();
        var teacher = await RegisterAndSignIn(original);
        RubricCriterionInput[] criteria =
        [
            new("Understanding", "Explains the concept", 10),
            new("Clarity", "Organizes the response", 5.25m)
        ];
        var created = await original.GetRequiredService<IReusableRubrics>().CreateAsync(new(" Oral review ", criteria));

        using var reopened = database.NewServices();
        reopened.GetRequiredService<TeacherSession>().SignIn(teacher);
        var library = reopened.GetRequiredService<IReusableRubrics>();
        Assert.Equal(new ReusableRubricSummary(created.Id, "Oral review"), Assert.Single(await library.ListAsync()));
        var stored = await library.GetAsync(created.Id);
        Assert.Equal("Oral review", stored.Title);
        Assert.Equal<RubricCriterionInput>(criteria, stored.Criteria);

        using var other = database.NewServices();
        await RegisterAndSignIn(other);
        var otherLibrary = other.GetRequiredService<IReusableRubrics>();
        Assert.Empty(await otherLibrary.ListAsync());
        await Assert.ThrowsAsync<TeacherRequestException>(() => otherLibrary.GetAsync(created.Id));
    }

    [PostgresFact]
    public async Task Assessment_delete_cascades_evidence_and_preserves_enrollment()
    {
        using var services = database.NewServices();
        var teacher = await RegisterAndSignIn(services);
        var section = await services.GetRequiredService<IClassSections>().CreateAsync(new("10-A", "Science", "10"));
        var assessment = NewAssessment(section.Id);
        var student = NewStudent();
        var session = NewSession(assessment.Id, section.Id, student.Id);
        var criterion = new RubricCriterion
        {
            Id = Guid.NewGuid(), AssessmentId = assessment.Id, Position = 1,
            Name = "Understanding", Description = "Explains the concept", MaxPoints = 10
        };

        await using (var context = database.NewContext())
        {
            context.AddRange(assessment, student, criterion, session,
                new Enrollment { ClassSectionId = section.Id, StudentId = student.Id },
                new TranscriptEntry { SessionId = session.Id, Position = 1, Speaker = TranscriptSpeaker.Student, Text = "Student response" },
                new SessionRubricScore { SessionId = session.Id, AssessmentId = assessment.Id, CriterionId = criterion.Id, SuggestedPoints = 7 },
                new TeacherReview { SessionId = session.Id, TeacherId = teacher.Id, FinalPoints = 8, ReviewedAt = DateTimeOffset.UtcNow });
            await context.SaveChangesAsync();
        }

        var deletion = services.GetRequiredService<IAssessmentDeletion>();
        var preview = await deletion.PreviewAsync(assessment.Id);
        Assert.Equal(1, preview.AnsweredStudentCount);
        await using (var beforeConfirmation = database.NewContext())
            Assert.True(await beforeConfirmation.Assessments.AnyAsync(x => x.Id == assessment.Id));
        Assert.Null(await deletion.ConfirmAsync(preview));

        await using var check = database.NewContext();
        Assert.False(await check.Assessments.AnyAsync(x => x.Id == assessment.Id));
        Assert.False(await check.AssessmentSessions.AnyAsync(x => x.Id == session.Id));
        Assert.False(await check.TranscriptEntries.AnyAsync(x => x.SessionId == session.Id));
        Assert.False(await check.SessionRubricScores.AnyAsync(x => x.SessionId == session.Id));
        Assert.False(await check.TeacherReviews.AnyAsync(x => x.SessionId == session.Id));
        Assert.True(await check.Enrollments.AnyAsync(x => x.StudentId == student.Id && x.ClassSectionId == section.Id));
    }

    [PostgresFact]
    public async Task Delete_requires_fresh_confirmation_when_answers_arrive()
    {
        using var services = database.NewServices();
        var (teacher, assessment, session) = await CreateDeleteScenario(services, answered: false);
        var deletion = services.GetRequiredService<IAssessmentDeletion>();
        var oldPreview = await deletion.PreviewAsync(assessment.Id);
        Assert.Equal(0, oldPreview.AnsweredStudentCount);

        await using (var writer = database.NewContext())
        await using (var transaction = await writer.Database.BeginTransactionAsync())
        {
            await writer.LockOwnedAssessmentAsync(assessment.Id, teacher.Id);
            var saved = await writer.AssessmentSessions.SingleAsync(x => x.Id == session.Id);
            saved.HasSavedAnswers = true;
            await writer.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        var updated = Assert.IsType<AssessmentDeletePreview>(await deletion.ConfirmAsync(oldPreview));
        Assert.Equal(1, updated.AnsweredStudentCount);
        await using var check = database.NewContext();
        Assert.True(await check.AssessmentSessions.AnyAsync(x => x.Id == session.Id));
        Assert.Null(await deletion.ConfirmAsync(updated));
    }

    [PostgresFact]
    public async Task Another_teacher_cannot_preview_or_confirm_deletion()
    {
        using var owner = database.NewServices();
        using var other = database.NewServices();
        var (_, assessment, _) = await CreateDeleteScenario(owner);
        await RegisterAndSignIn(other);
        var preview = await owner.GetRequiredService<IAssessmentDeletion>().PreviewAsync(assessment.Id);
        var deletion = other.GetRequiredService<IAssessmentDeletion>();

        await Assert.ThrowsAsync<TeacherRequestException>(() => deletion.PreviewAsync(assessment.Id));
        await Assert.ThrowsAsync<TeacherRequestException>(() => deletion.ConfirmAsync(preview));
        await using var check = database.NewContext();
        Assert.True(await check.Assessments.AnyAsync(x => x.Id == assessment.Id));
    }

    [PostgresFact]
    public async Task Failed_delete_commit_restores_assessment_and_session()
    {
        var interceptor = new FailingCommit();
        using var services = database.NewServices(interceptor);
        var (_, assessment, session) = await CreateDeleteScenario(services);
        var deletion = services.GetRequiredService<IAssessmentDeletion>();
        var preview = await deletion.PreviewAsync(assessment.Id);

        interceptor.Armed = true;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => deletion.ConfirmAsync(preview));
        Assert.Equal("Injected commit failure.", error.Message);

        await using var check = database.NewContext();
        Assert.True(await check.Assessments.AnyAsync(x => x.Id == assessment.Id));
        Assert.True(await check.AssessmentSessions.AnyAsync(x => x.Id == session.Id));
    }

    private async Task<(TeacherIdentity Teacher, Assessment Assessment, AssessmentSession Session)> CreateDeleteScenario(
        IServiceProvider services, bool answered = true)
    {
        var teacher = await RegisterAndSignIn(services);
        var section = await services.GetRequiredService<IClassSections>().CreateAsync(new("10-A", "Science", "10"));
        var assessment = NewAssessment(section.Id);
        var student = NewStudent();
        var session = NewSession(assessment.Id, section.Id, student.Id);
        if (!answered)
        {
            session.HasSavedAnswers = false;
            session.Status = AttemptStatus.InProgress;
            session.SubmittedAt = null;
        }

        await using var context = database.NewContext();
        context.AddRange(assessment, student, session, new Enrollment { ClassSectionId = section.Id, StudentId = student.Id });
        await context.SaveChangesAsync();
        return (teacher, assessment, session);
    }

    private sealed class FailingCommit : DbTransactionInterceptor
    {
        public bool Armed { get; set; }

        public override ValueTask<InterceptionResult> TransactionCommittingAsync(
            DbTransaction transaction, TransactionEventData eventData, InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            if (Armed)
                throw new InvalidOperationException("Injected commit failure.");

            return ValueTask.FromResult(result);
        }
    }

    [PostgresFact]
    public async Task Attempt_must_reference_enrollment_in_assessment_section()
    {
        using var services = database.NewServices();
        await RegisterAndSignIn(services);
        var sections = services.GetRequiredService<IClassSections>();
        var assessmentSection = await sections.CreateAsync(new("10-A", "Science", "10"));
        var otherSection = await sections.CreateAsync(new("10-B", "Science", "10"));
        var assessment = NewAssessment(assessmentSection.Id);
        var student = NewStudent();

        await using var context = database.NewContext();
        context.AddRange(assessment, student, new Enrollment { ClassSectionId = otherSection.Id, StudentId = student.Id });
        await context.SaveChangesAsync();

        context.Add(NewSession(assessment.Id, assessmentSection.Id, student.Id));
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, Assert.IsType<PostgresException>(exception.InnerException).SqlState);
    }

    private static RegisterTeacher NewTeacher() => new(
        $"teacher{Guid.NewGuid():N}@gmail.com", $"00{Guid.NewGuid():N}", "Test", null, "Teacher", TestPassword, TestPassword);

    private static async Task<TeacherIdentity> RegisterAndSignIn(IServiceProvider services)
    {
        var accounts = services.GetRequiredService<ITeacherAccounts>();
        var request = NewTeacher();
        await accounts.RegisterAsync(request);
        return Assert.IsType<TeacherIdentity>(await accounts.SignInAsync(request.Gmail, request.Password));
    }

    private static Assessment NewAssessment(Guid sectionId) => new()
    {
        Id = Guid.NewGuid(), ClassSectionId = sectionId, Title = "Oral review",
        Description = "Scientific concepts", Deadline = DateTimeOffset.UtcNow.AddDays(1)
    };

    private static Student NewStudent() => new()
    {
        Id = Guid.NewGuid(), ExternalId = Guid.NewGuid().ToString("N"), Name = "Test Student"
    };

    private static AssessmentSession NewSession(Guid assessmentId, Guid sectionId, Guid studentId)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new()
        {
            Id = Guid.NewGuid(), AssessmentId = assessmentId, ClassSectionId = sectionId, StudentId = studentId,
            StartedAt = now.AddMinutes(-10), SubmittedAt = now, HasSavedAnswers = true, Status = AttemptStatus.Submitted
        };
    }
}

public sealed class PostgresFactAttribute : FactAttribute
{
    public PostgresFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(PostgresFixture.ConnectionVariable)))
            Skip = $"Set {PostgresFixture.ConnectionVariable} to a disposable PostgreSQL database.";
    }
}

public sealed class PostgresFixture : IAsyncLifetime
{
    internal const string ConnectionVariable = "SAYSAI_TEST_POSTGRES";

    private static string ConnectionString => Environment.GetEnvironmentVariable(ConnectionVariable)
        ?? throw new InvalidOperationException($"Set {ConnectionVariable} to a disposable test database.");

    internal ServiceProvider NewServices(IInterceptor? interceptor = null)
    {
        var services = new ServiceCollection().AddTeacherData(ConnectionString);
        if (interceptor is not null)
            services.AddDbContextFactory<TeacherDbContext>(options => options.AddInterceptors(interceptor));

        return services.BuildServiceProvider();
    }

    internal TeacherDbContext NewContext() => new(new DbContextOptionsBuilder<TeacherDbContext>().UseNpgsql(ConnectionString).Options);

    public async Task InitializeAsync()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(ConnectionVariable)))
            return;

        await using var context = NewContext();
        await context.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
