namespace SaysAI.Teacher.Application;

public sealed record CreateClassSection(string SectionName, string Subject, string GradeLevel);

public sealed record ClassSectionDetails(
    Guid Id,
    string SectionName,
    string Subject,
    string GradeLevel,
    string InviteCode);

public interface IClassSections
{
    Task<IReadOnlyList<ClassSectionDetails>> ListAsync(CancellationToken cancellationToken = default);
    Task<ClassSectionDetails> CreateAsync(CreateClassSection request, CancellationToken cancellationToken = default);
}
