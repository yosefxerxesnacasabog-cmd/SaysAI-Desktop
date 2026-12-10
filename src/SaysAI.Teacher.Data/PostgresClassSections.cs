using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using SaysAI.Teacher.Application;
using static SaysAI.Teacher.Data.DataRules;

namespace SaysAI.Teacher.Data;

internal sealed class PostgresClassSections(IDbContextFactory<TeacherDbContext> database, TeacherSession session) : IClassSections
{
    public async Task<IReadOnlyList<ClassSectionDetails>> ListAsync(CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        return await context.ClassSections.AsNoTracking()
            .Where(x => x.TeacherId == teacherId)
            .OrderBy(x => x.SectionName).ThenBy(x => x.Id)
            .Select(x => new ClassSectionDetails(x.Id, x.SectionName, x.Subject, x.GradeLevel, x.InviteCode))
            .ToListAsync(cancellationToken);
    }

    public async Task<ClassSectionDetails> CreateAsync(CreateClassSection request, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        if (request is null) throw new TeacherRequestException("Supply class details.", nameof(request));
        string grade = RequiredText(request.GradeLevel, 32, nameof(request.GradeLevel));
        if (grade is not ("7" or "8" or "9" or "10"))
            throw new TeacherRequestException("Select Grade 7, 8, 9 or 10.", nameof(request.GradeLevel));
        var section = new ClassSection
        {
            Id = Guid.NewGuid(),
            TeacherId = teacherId,
            SectionName = RequiredText(request.SectionName, 100, nameof(request.SectionName)),
            Subject = RequiredText(request.Subject, 100, nameof(request.Subject)),
            GradeLevel = grade,
            InviteCode = string.Empty
        };

        await using var context = await database.CreateDbContextAsync(cancellationToken);
        context.ClassSections.Add(section);
        for (int attempt = 0; attempt < 4; attempt++)
        {
            section.InviteCode = RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 10);

            try
            {
                await context.SaveChangesAsync(cancellationToken);
                return new ClassSectionDetails(section.Id, section.SectionName, section.Subject, section.GradeLevel, section.InviteCode);
            }
            catch (DbUpdateException exception) when (IsUniqueViolation(exception, "uq_class_sections_invite_code"))
            {
                // EF leaves the section in Added state after a failed insert, so it can retry with a new code.
            }
        }

        throw new TeacherRequestException("An invite code could not be generated. Try again.");
    }
}
