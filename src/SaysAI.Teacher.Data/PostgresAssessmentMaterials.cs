using Microsoft.EntityFrameworkCore;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Data;

internal sealed class PostgresAssessmentMaterials(IDbContextFactory<TeacherDbContext> database, TeacherSession session) : IAssessmentMaterials
{
    public async Task<AssessmentMaterialContent> GetAsync(Guid assessmentId, Guid materialId, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId(); cancellationToken.ThrowIfCancellationRequested();
        if (assessmentId == Guid.Empty) throw new TeacherRequestException("Select an assessment.", nameof(assessmentId));
        if (materialId == Guid.Empty) throw new TeacherRequestException("Select a material.", nameof(materialId));
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        var material = await context.LearningMaterials.AsNoTracking().Where(m => m.Id == materialId && m.AssessmentId == assessmentId &&
            context.OwnedAssessments(teacherId).Any(a => a.Id == m.AssessmentId))
            .Select(m => new { m.Id, m.FileName, m.ContentType, m.Content }).SingleOrDefaultAsync(cancellationToken)
            ?? throw new TeacherRequestException("Assessment material is unavailable.", nameof(materialId));
        return new(material.Id, material.FileName, material.ContentType, material.Content);
    }
}
