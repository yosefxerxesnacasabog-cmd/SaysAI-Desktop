using Microsoft.EntityFrameworkCore;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Data;

public static class AssessmentWriteLock
{
    internal static IQueryable<Assessment> OwnedAssessments(this TeacherDbContext context, Guid teacherId) =>
        context.Assessments.Where(assessment => context.ClassSections.Any(section =>
            section.Id == assessment.ClassSectionId && section.TeacherId == teacherId));

    // Acquire before reading or changing an assessment's sessions, evidence, or reviews.
    // The caller keeps the transaction open until all related writes commit.
    public static async Task LockOwnedAssessmentAsync(
        this TeacherDbContext context, Guid assessmentId, Guid teacherId, CancellationToken cancellationToken = default)
    {
        if (context.Database.CurrentTransaction is null)
            throw new InvalidOperationException("Begin a transaction before locking an assessment.");

        var rows = await context.Database.SqlQuery<Guid>($"""
            SELECT assessment."Id"
            FROM assessments AS assessment
            JOIN class_sections AS section ON section."Id" = assessment."ClassSectionId"
            WHERE assessment."Id" = {assessmentId} AND section."TeacherId" = {teacherId}
            FOR UPDATE OF assessment FOR SHARE OF section
            """).ToListAsync(cancellationToken);

        if (rows.Count == 0)
            throw new TeacherRequestException("Assessment is unavailable.");
    }
}
