using Microsoft.EntityFrameworkCore;
using SaysAI.Teacher.Application;
using static SaysAI.Teacher.Data.DataRules;

namespace SaysAI.Teacher.Data;

internal sealed class PostgresReusableRubrics(
    IDbContextFactory<TeacherDbContext> database, TeacherSession session) : IReusableRubrics
{
    public async Task<IReadOnlyList<ReusableRubricSummary>> ListAsync(CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        return await context.ReusableRubrics.AsNoTracking()
            .Where(rubric => rubric.TeacherId == teacherId)
            .OrderBy(rubric => rubric.Title).ThenBy(rubric => rubric.Id)
            .Select(rubric => new ReusableRubricSummary(rubric.Id, rubric.Title))
            .ToListAsync(cancellationToken);
    }

    public async Task<ReusableRubricDetails> GetAsync(Guid rubricId, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        var rubric = await context.ReusableRubrics.AsNoTracking()
            .Include(rubric => rubric.Criteria)
            .SingleOrDefaultAsync(rubric => rubric.Id == rubricId && rubric.TeacherId == teacherId, cancellationToken)
            ?? throw new TeacherRequestException("The selected rubric is unavailable.", nameof(rubricId));
        return ToDetails(rubric);
    }

    public async Task<ReusableRubricDetails> CreateAsync(
        CreateReusableRubric request, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        var rubric = new ReusableRubric
        {
            Id = Guid.NewGuid(),
            TeacherId = teacherId,
            Title = RequiredText(request.Title, 160, nameof(request.Title))
        };
        if (request.Criteria is not { Count: > 0 })
            throw new TeacherRequestException("Add at least one criterion.", nameof(request.Criteria));

        for (int index = 0; index < request.Criteria.Count; index++)
        {
            var criterion = request.Criteria[index];
            string field = $"{nameof(request.Criteria)}[{index}]";
            if (criterion is null)
                throw new TeacherRequestException("Enter a criterion.", field);
            string? description = criterion.Description?.Trim();
            if (string.IsNullOrEmpty(description))
                throw new TeacherRequestException("Enter a criterion description.", $"{field}.{nameof(criterion.Description)}");
            if (criterion.MaxPoints is <= 0 or > 99_999_999.99m ||
                decimal.Round(criterion.MaxPoints, 2) != criterion.MaxPoints)
            {
                throw new TeacherRequestException(
                    "Enter positive points up to 99,999,999.99 with at most two decimal places.",
                    $"{field}.{nameof(criterion.MaxPoints)}");
            }

            rubric.Criteria.Add(new ReusableRubricCriterion
            {
                RubricId = rubric.Id,
                Position = index + 1,
                Name = RequiredText(criterion.Name, 120, $"{field}.{nameof(criterion.Name)}"),
                Description = description,
                MaxPoints = criterion.MaxPoints
            });
        }

        await using var context = await database.CreateDbContextAsync(cancellationToken);
        context.ReusableRubrics.Add(rubric);
        await context.SaveChangesAsync(cancellationToken);
        return ToDetails(rubric);
    }

    private static ReusableRubricDetails ToDetails(ReusableRubric rubric) => new(
        rubric.Id,
        rubric.Title,
        rubric.Criteria.OrderBy(criterion => criterion.Position)
            .Select(criterion => new RubricCriterionInput(criterion.Name, criterion.Description, criterion.MaxPoints))
            .ToArray());
}
