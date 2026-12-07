namespace SaysAI.Teacher.Application;

public sealed record CreateReusableRubric(string Title, IReadOnlyList<RubricCriterionInput> Criteria);

public sealed record ReusableRubricSummary(Guid Id, string Title);

public sealed record ReusableRubricDetails(Guid Id, string Title, IReadOnlyList<RubricCriterionInput> Criteria);

public interface IReusableRubrics
{
    Task<IReadOnlyList<ReusableRubricSummary>> ListAsync(CancellationToken cancellationToken = default);
    Task<ReusableRubricDetails> GetAsync(Guid rubricId, CancellationToken cancellationToken = default);
    Task<ReusableRubricDetails> CreateAsync(CreateReusableRubric request, CancellationToken cancellationToken = default);
}
