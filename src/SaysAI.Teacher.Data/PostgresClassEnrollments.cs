using Microsoft.EntityFrameworkCore;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Data;

internal sealed class PostgresClassEnrollments(IDbContextFactory<TeacherDbContext> database, TeacherSession session) : IClassEnrollments
{
    public async Task<IReadOnlyList<ClassStudentRow>> ListAsync(Guid classSectionId, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId(); cancellationToken.ThrowIfCancellationRequested();
        if (classSectionId == Guid.Empty) throw new TeacherRequestException("Select a class.", nameof(classSectionId));
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        return await context.ClassSections.AsNoTracking().Where(c => c.Id == classSectionId && c.TeacherId == teacherId)
            .Select(c => (from e in context.Enrollments
                          join s in context.Students on e.StudentId equals s.Id
                          where e.ClassSectionId == c.Id orderby s.Name, s.Id
                          select new ClassStudentRow(s.Id, s.Name)).ToList()).SingleOrDefaultAsync(cancellationToken)
            ?? throw new TeacherRequestException("Class is unavailable.", nameof(classSectionId));
    }
}
