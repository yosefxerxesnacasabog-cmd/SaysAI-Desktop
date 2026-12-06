using System.Net.Mail;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using SaysAI.Teacher.Application;
using static SaysAI.Teacher.Data.DataRules;

namespace SaysAI.Teacher.Data;

internal sealed class PostgresTeacherAccounts(
    IDbContextFactory<TeacherDbContext> database,
    IPasswordHasher<TeacherAccount> passwordHasher,
    TeacherSession session) : ITeacherAccounts
{
    public async Task<TeacherIdentity> RegisterAsync(RegisterTeacher request, CancellationToken cancellationToken = default)
    {
        string gmail = NormalizeGmail(request.Gmail)
            ?? throw new TeacherRequestException("Enter a valid Gmail address.", nameof(request.Gmail));

        if (request.Password is null || request.Password.Length is < 12 or > 128)
            throw new TeacherRequestException("Use between 12 and 128 characters.", nameof(request.Password));

        if (!string.Equals(request.Password, request.ConfirmPassword, StringComparison.Ordinal))
            throw new TeacherRequestException("Passwords must match.", nameof(request.ConfirmPassword));

        var teacher = new TeacherAccount
        {
            Id = Guid.NewGuid(),
            Gmail = gmail,
            TeacherIdNumber = RequiredText(request.TeacherIdNumber, 64, nameof(request.TeacherIdNumber)).ToUpperInvariant(),
            FirstName = RequiredText(request.FirstName, 100, nameof(request.FirstName)),
            MiddleName = string.IsNullOrWhiteSpace(request.MiddleName) ? null : RequiredText(request.MiddleName, 100, nameof(request.MiddleName)),
            LastName = RequiredText(request.LastName, 100, nameof(request.LastName)),
            PasswordHash = string.Empty
        };
        teacher.PasswordHash = passwordHasher.HashPassword(teacher, request.Password);

        await using var context = await database.CreateDbContextAsync(cancellationToken);
        context.Teachers.Add(teacher);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception, "uq_teachers_gmail"))
        {
            throw new TeacherRequestException("This Gmail address is already registered.", nameof(request.Gmail));
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception, "uq_teachers_number"))
        {
            throw new TeacherRequestException("This teacher ID number is already registered.", nameof(request.TeacherIdNumber));
        }

        return ToIdentity(teacher);
    }

    public async Task<TeacherIdentity?> SignInAsync(string gmail, string password, CancellationToken cancellationToken = default)
    {
        string? email = NormalizeGmail(gmail);
        if (email is null || string.IsNullOrEmpty(password) || password.Length > 128)
            return null;

        await using var context = await database.CreateDbContextAsync(cancellationToken);
        TeacherAccount? teacher = await context.Teachers.SingleOrDefaultAsync(x => x.Gmail == email, cancellationToken);
        if (teacher is null)
            return null;

        PasswordVerificationResult verification = passwordHasher.VerifyHashedPassword(teacher, teacher.PasswordHash, password);
        if (verification == PasswordVerificationResult.Failed)
            return null;

        if (verification == PasswordVerificationResult.SuccessRehashNeeded)
        {
            teacher.PasswordHash = passwordHasher.HashPassword(teacher, password);
            await context.SaveChangesAsync(cancellationToken);
        }

        TeacherIdentity identity = ToIdentity(teacher);
        session.SignIn(identity);
        return identity;
    }

    public void SignOut() => session.SignOut();

    private static string? NormalizeGmail(string gmail)
    {
        string? value = gmail?.Trim();
        if (value is null || value.Length > 254 || !MailAddress.TryCreate(value, out MailAddress? address) ||
            !address.Address.Equals(value, StringComparison.OrdinalIgnoreCase) ||
            !address.Host.Equals("gmail.com", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return address.Address.ToLowerInvariant();
    }

    private static TeacherIdentity ToIdentity(TeacherAccount teacher) => new(
        teacher.Id, teacher.Gmail, teacher.TeacherIdNumber, teacher.FirstName, teacher.MiddleName, teacher.LastName);
}
