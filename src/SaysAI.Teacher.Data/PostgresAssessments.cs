using System.Data;
using Microsoft.EntityFrameworkCore;
using SaysAI.Teacher.Application;
using static SaysAI.Teacher.Data.DataRules;

namespace SaysAI.Teacher.Data;

internal sealed class PostgresAssessments(IDbContextFactory<TeacherDbContext> database, TeacherSession session)
    : IAssessments, IAssessmentDetails, IAssessmentListQueries
{
    public async Task<IReadOnlyList<AssessmentSummary>> ListAsync(Guid classSectionId, CancellationToken cancellationToken = default)
        => await ListAsync(classSectionId, new AssessmentListQuery(), cancellationToken);

    public async Task<IReadOnlyList<AssessmentSummary>> ListAsync(Guid classSectionId, AssessmentListQuery query, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        cancellationToken.ThrowIfCancellationRequested();
        RequireId(classSectionId, nameof(classSectionId));
        if (query is null) throw new TeacherRequestException("Supply an assessment query.", nameof(query));
        if (!Enum.IsDefined(query.Sort)) throw new TeacherRequestException("Select a supported assessment order.", "Sort");
        string? pattern = LiteralContainsPattern(query.Search);
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        var assessments = context.Assessments.AsNoTracking().Where(a => a.ClassSectionId == classSectionId);
        if (pattern is not null) assessments = assessments.Where(a => EF.Functions.ILike(a.Title, pattern, "\\"));
        var ordered = query.Sort switch
        {
            AssessmentSort.DeadlineDescending => assessments.OrderByDescending(a => a.Deadline).ThenBy(a => a.Title).ThenBy(a => a.Id),
            AssessmentSort.TitleAscending => assessments.OrderBy(a => a.Title).ThenBy(a => a.Deadline).ThenBy(a => a.Id),
            AssessmentSort.TitleDescending => assessments.OrderByDescending(a => a.Title).ThenBy(a => a.Deadline).ThenBy(a => a.Id),
            _ => assessments.OrderBy(a => a.Deadline).ThenBy(a => a.Title).ThenBy(a => a.Id)
        };
        // One statement: even an empty list is authorized within the same snapshot.
        return await context.ClassSections.AsNoTracking()
            .Where(c => c.Id == classSectionId && c.TeacherId == teacherId)
            .Select(c => ordered.Where(a => a.ClassSectionId == c.Id)
                .Select(a => new AssessmentSummary(a.Id, a.ClassSectionId, a.Title, a.Description, a.Deadline)).ToList())
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new TeacherRequestException("Class section is unavailable.", nameof(classSectionId));
    }

    public async Task<AssessmentSummary> CreateAsync(Guid classSectionId, CreateAssessment request, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        cancellationToken.ThrowIfCancellationRequested();
        RequireId(classSectionId, nameof(classSectionId));
        if (request is null) throw new TeacherRequestException("Supply assessment configuration.", nameof(request));
        AssessmentLimits.ValidateRubricSelection(request);
        var assessment = new Assessment
        {
            Id = Guid.NewGuid(), ClassSectionId = classSectionId,
            Title = Text(request.Title, 160, "Title"),
            Description = Text(request.Description, int.MaxValue, "Description"),
            Deadline = Deadline(request.Deadline)
        };
        if (request.Questions is not { Count: > 0 })
            throw new TeacherRequestException("Add at least one question.", "Questions");
        var questions = request.Questions.Select((q, i) => new AssessmentQuestion
        {
            Id = Guid.NewGuid(), AssessmentId = assessment.Id, Position = i + 1,
            Text = Text(q?.Text!, int.MaxValue, $"Questions[{i}].Text")
        }).ToArray();
        if (request.Materials is null) throw new TeacherRequestException("Supply a materials collection (which may be empty).", "Materials");
        var inputs = request.Materials.ToArray();
        for (int i = 0; i < inputs.Length; i++)
            if (inputs[i] is null) throw new TeacherRequestException("Supply a material.", $"Materials[{i}]");
        LearningMaterialValidation.ValidateSizes(inputs.Select(m => (long)m.Content.Length));
        var materials = inputs.Select((m, i) =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            // Snapshot caller-owned memory before validation, and persist that exact snapshot.
            byte[] bytes = m.Content.ToArray();
            var snapshot = m with { Content = bytes };
            string mime = LearningMaterialValidation.Validate(snapshot, $"Materials[{i}]", cancellationToken);
            return new LearningMaterial
            {
                Id = Guid.NewGuid(), AssessmentId = assessment.Id, FileName = snapshot.FileName.Trim(),
                ContentType = mime, Content = bytes
            };
        }).ToArray();
        // Validate custom criteria before connecting; saved criteria are read and validated in the transaction.
        var criteria = request.ReusableRubricId is null ? CopyCriteria(assessment.Id, request.Criteria.ToArray()) : null;
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var ownedClass = await context.Database.SqlQuery<Guid>($"""
            SELECT "Id" FROM class_sections WHERE "Id" = {classSectionId} AND "TeacherId" = {teacherId} FOR SHARE
            """).ToListAsync(cancellationToken);
        if (ownedClass.Count == 0) throw new TeacherRequestException("Class section is unavailable.", nameof(classSectionId));
        if (request.ReusableRubricId is { } rubricId)
        {
            var ownedRubric = await context.Database.SqlQuery<Guid>($"""
                SELECT "Id" FROM reusable_rubrics WHERE "Id" = {rubricId} AND "TeacherId" = {teacherId} FOR SHARE
                """).ToListAsync(cancellationToken);
            if (ownedRubric.Count == 0) throw new TeacherRequestException("The selected rubric is unavailable.", "ReusableRubricId");
            var saved = await context.Set<ReusableRubricCriterion>().AsNoTracking().Where(c => c.RubricId == rubricId)
                .OrderBy(c => c.Position).Select(c => new RubricCriterionInput(c.Name, c.Description, c.MaxPoints))
                .ToListAsync(cancellationToken);
            criteria = CopyCriteria(assessment.Id, saved);
        }
        context.Add(assessment);
        context.AddRange(questions);
        context.AddRange(criteria!);
        context.AddRange(materials);
        await context.SaveChangesAsync(cancellationToken);
        // Return actual database values, including PostgreSQL timestamp precision.
        await context.Entry(assessment).ReloadAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Summary(assessment);
    }

    public async Task<AssessmentDetails> GetAsync(Guid assessmentId, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        RequireId(assessmentId, nameof(assessmentId));
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        // Coherent read of all parts even when a concurrent deletion commits between queries.
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var assessment = await context.OwnedAssessments(teacherId).AsNoTracking().Where(a => a.Id == assessmentId)
            .Select(a => new AssessmentSummary(a.Id, a.ClassSectionId, a.Title, a.Description, a.Deadline))
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new TeacherRequestException("Assessment is unavailable.", nameof(assessmentId));
        var criteria = await context.RubricCriteria.AsNoTracking().Where(c => c.AssessmentId == assessmentId)
            .OrderBy(c => c.Position).ThenBy(c => c.Id)
            .Select(c => new AssessmentCriterionDetails(c.Id, c.Position, c.Name, c.Description, c.MaxPoints)).ToListAsync(cancellationToken);
        var questions = await context.AssessmentQuestions.AsNoTracking().Where(q => q.AssessmentId == assessmentId)
            .OrderBy(q => q.Position).ThenBy(q => q.Id)
            .Select(q => new AssessmentQuestionDetails(q.Id, q.Position, q.Text)).ToListAsync(cancellationToken);
        var materials = await context.LearningMaterials.AsNoTracking().Where(m => m.AssessmentId == assessmentId)
            .OrderBy(m => m.FileName).ThenBy(m => m.Id)
            .Select(m => new LearningMaterialMetadata(m.Id, m.FileName, m.ContentType, (long)m.Content.Length)).ToListAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new(assessment, criteria, questions, materials);
    }

    public async Task<AssessmentSummary> EditAsync(Guid assessmentId, EditAssessment request, CancellationToken cancellationToken = default)
    {
        Guid teacherId = session.RequireTeacherId();
        RequireId(assessmentId, nameof(assessmentId));
        if (request is null) throw new TeacherRequestException("Supply assessment changes.", nameof(request));
        string description = Text(request.Description, int.MaxValue, "Description");
        var deadline = Deadline(request.Deadline);
        await using var context = await database.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        await context.LockOwnedAssessmentAsync(assessmentId, teacherId, cancellationToken);
        var assessment = await context.OwnedAssessments(teacherId).SingleAsync(a => a.Id == assessmentId, cancellationToken);
        assessment.Description = description;
        assessment.Deadline = deadline;
        await context.SaveChangesAsync(cancellationToken);
        await context.Entry(assessment).ReloadAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return Summary(assessment);
    }

    private static RubricCriterion[] CopyCriteria(Guid assessmentId, IReadOnlyList<RubricCriterionInput> inputs)
    {
        if (inputs.Count == 0) throw new TeacherRequestException("Add at least one criterion.", "Criteria");
        decimal total = 0;
        var result = new RubricCriterion[inputs.Count];
        for (int i = 0; i < inputs.Count; i++)
        {
            string field = $"Criteria[{i}]";
            var input = inputs[i] ?? throw new TeacherRequestException("Supply a criterion.", field);
            if (input.MaxPoints <= 0 || !AssessmentLimits.IsStoredPoints(input.MaxPoints))
                throw new TeacherRequestException("Enter positive points up to 99,999,999.99 with at most two decimal places.", field + ".MaxPoints");
            if (input.MaxPoints > AssessmentLimits.MaximumStoredPoints - total)
                throw new TeacherRequestException("Combined rubric maximum must not exceed 99,999,999.99.", "Criteria");
            total += input.MaxPoints;
            result[i] = new RubricCriterion
            {
                Id = Guid.NewGuid(), AssessmentId = assessmentId, Position = i + 1,
                Name = Text(input.Name, 120, field + ".Name"),
                Description = Text(input.Description, int.MaxValue, field + ".Description"), MaxPoints = input.MaxPoints
            };
        }
        return result;
    }

    private static void RequireId(Guid id, string field)
    {
        if (id == Guid.Empty) throw new TeacherRequestException("Supply a nonempty identifier.", field);
    }
    private static string Text(string value, int limit, string field)
    {
        string text = RequiredText(value, limit, field);
        if (text.Contains('\0')) throw new TeacherRequestException("Text must not contain a NUL character.", field);
        try { _ = new System.Text.UTF8Encoding(false, true).GetByteCount(text); }
        catch (System.Text.EncoderFallbackException) { throw new TeacherRequestException("Text contains invalid Unicode.", field); }
        return text;
    }
    private static DateTimeOffset Deadline(DateTimeOffset value) => value == default
        ? throw new TeacherRequestException("Supply a deadline with an explicit timezone.", "Deadline") : value.ToUniversalTime();
    private static AssessmentSummary Summary(Assessment a) => new(a.Id, a.ClassSectionId, a.Title, a.Description, a.Deadline);
}
