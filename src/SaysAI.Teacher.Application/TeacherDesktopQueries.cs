namespace SaysAI.Teacher.Application;

// Additive capabilities: provisional coordination contract, awaiting Hannah/Xerxes acknowledgment.
public sealed record ClassStudentRow(Guid StudentId, string StudentName);
public interface IClassEnrollments
{
    Task<IReadOnlyList<ClassStudentRow>> ListAsync(Guid classSectionId, CancellationToken cancellationToken = default);
}

public enum AssessmentSort { DeadlineAscending, DeadlineDescending, TitleAscending, TitleDescending }
public sealed record AssessmentListQuery(string? Search = null, AssessmentSort Sort = AssessmentSort.DeadlineAscending);
public interface IAssessmentListQueries
{
    Task<IReadOnlyList<AssessmentSummary>> ListAsync(Guid classSectionId, AssessmentListQuery query, CancellationToken cancellationToken = default);
}

public enum RosterSort { NameAscending, NameDescending, StatusAscending, StatusDescending }
public sealed record AssessmentRosterQuery(int Page = 1, string? Search = null, AttemptStatus? Status = null, RosterSort Sort = RosterSort.NameAscending);
public interface IAssessmentRosterQueries
{
    Task<AssessmentRosterPage> GetRosterAsync(Guid assessmentId, AssessmentRosterQuery query, CancellationToken cancellationToken = default);
}

public sealed record AssessmentMaterialContent(Guid MaterialId, string FileName, string ContentType, ReadOnlyMemory<byte> Content);
public interface IAssessmentMaterials
{
    Task<AssessmentMaterialContent> GetAsync(Guid assessmentId, Guid materialId, CancellationToken cancellationToken = default);
}
