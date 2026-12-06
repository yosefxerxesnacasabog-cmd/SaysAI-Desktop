namespace SaysAI.Teacher.Application;

public sealed record RegisterTeacher(
    string Gmail,
    string TeacherIdNumber,
    string FirstName,
    string? MiddleName,
    string LastName,
    string Password,
    string ConfirmPassword)
{
    public override string ToString() => nameof(RegisterTeacher);
}

public sealed record TeacherIdentity(
    Guid Id,
    string Gmail,
    string TeacherIdNumber,
    string FirstName,
    string? MiddleName,
    string LastName);

public interface ITeacherAccounts
{
    Task<TeacherIdentity> RegisterAsync(RegisterTeacher request, CancellationToken cancellationToken = default);
    Task<TeacherIdentity?> SignInAsync(string gmail, string password, CancellationToken cancellationToken = default);
    void SignOut();
}

public sealed class TeacherSession
{
    public TeacherIdentity? Current { get; private set; }

    public void SignIn(TeacherIdentity teacher) => Current = teacher;

    public void SignOut() => Current = null;

    public Guid RequireTeacherId() => Current?.Id
        ?? throw new TeacherRequestException("Sign in to continue.");
}

public sealed class TeacherRequestException(string message, string? field = null) : Exception(message)
{
    public string? Field { get; } = field;
}
