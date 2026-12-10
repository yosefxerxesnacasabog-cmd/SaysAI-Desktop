# Stephen — teacher desktop data revision

Baseline: latest fetched origin/main `f393006d16b49ab3abf6f69a86200fccde6756c0`, including PR #3 and ancestor `e1c37458e4001e7f6b8fd8d91ed921eff19b1566`. Branch `feature/teacher-desktop-data` already existed at exactly this revision with a clean tree; no branch was overwritten or merged.

## Coordination status: PROVISIONAL — acknowledgment pending

Published before implementation. No already-agreed alternative was found in repository contracts/handoffs. These additive interfaces follow Stephen's assignment proposal; acknowledgment from Hannah and Xerxes has **not** been received or claimed. Backend implementation can proceed compatibly; visual wiring and acceptance remain their responsibility.

Exact definitions and default values are in `src/SaysAI.Teacher.Application/TeacherDesktopQueries.cs`:

```csharp
public sealed record ClassStudentRow(Guid StudentId, string StudentName);
public interface IClassEnrollments {
    Task<IReadOnlyList<ClassStudentRow>> ListAsync(Guid classSectionId, CancellationToken cancellationToken = default);
}
public enum AssessmentSort { DeadlineAscending, DeadlineDescending, TitleAscending, TitleDescending }
public sealed record AssessmentListQuery(string? Search = null, AssessmentSort Sort = AssessmentSort.DeadlineAscending);
public interface IAssessmentListQueries {
    Task<IReadOnlyList<AssessmentSummary>> ListAsync(Guid classSectionId, AssessmentListQuery query, CancellationToken cancellationToken = default);
}
public enum RosterSort { NameAscending, NameDescending, StatusAscending, StatusDescending }
public sealed record AssessmentRosterQuery(int Page = 1, string? Search = null, AttemptStatus? Status = null, RosterSort Sort = RosterSort.NameAscending);
public interface IAssessmentRosterQueries {
    Task<AssessmentRosterPage> GetRosterAsync(Guid assessmentId, AssessmentRosterQuery query, CancellationToken cancellationToken = default);
}
public sealed record AssessmentMaterialContent(Guid MaterialId, string FileName, string ContentType, ReadOnlyMemory<byte> Content);
public interface IAssessmentMaterials {
    Task<AssessmentMaterialContent> GetAsync(Guid assessmentId, Guid materialId, CancellationToken cancellationToken = default);
}
// Added init property; the existing positional constructor and PageSize=10 remain unchanged:
// public int FilteredTotalStudents { get; init; } = TotalStudents;
```

All capabilities require sign-in and current teacher ownership. Invalid/null query values, invalid enum/page values and invalid identifiers raise TeacherRequestException with an actionable Field. Missing and foreign resources share unavailable errors. Tokens propagate cancellation; no successful writes occur in these read operations.

Enrollment query includes every enrolled student, even without sessions, sorted Name then internal Id ascending. Owned empty classes return empty lists. Assessment queries include all owned class assessments; no publication/draft status is invented. Search trims surrounding whitespace, treats null/empty/whitespace as absent, and performs case-insensitive literal substring matching in PostgreSQL. Percent, underscore and backslash are escaped, never interpreted as user wildcards; NUL/invalid Unicode search is rejected. SQL parameters carry all search values.

Assessment order: DeadlineAscending = Deadline/Title/Id ascending; DeadlineDescending = deadline descending then title/id ascending; TitleAscending = Title/Deadline/Id ascending; TitleDescending = title descending then deadline/id ascending. Database collation determines textual ordering. Existing IAssessments.ListAsync retains its original unfiltered deadline/title/id behavior.

Roster Counts and TotalStudents always cover all class enrollments for the selected assessment. FilteredTotalStudents counts search/status matches **before** pagination; Students contains only the matching requested page. Null Status means all; valid statuses are NotAttempted, InProgress, Submitted. Reviewed remains Submitted. Name sort uses the chosen name direction then Id ascending. Status order is NotAttempted -> InProgress -> Submitted (descending reverses it), then Name/Id ascending. Counts, filtered totals and page share RepeatableRead. Nonpositive pages/unknown enums fail; beyond-last or no-match pages return no rows without clamping Page; offset arithmetic is overflow-safe. **Hannah must reset Page to 1 whenever filters or sorting change.**

Material retrieval loads only the requested assessment-owned attachment, returning the exact stored filename/type/bytes. Existing detail queries remain metadata-only. No filesystem behavior belongs in these services. **The stored filename is metadata, never a trusted path**: Hannah must choose a safe unique temporary location, strip/reject traversal, prevent collisions/overwrite, manage file lifetime and launch the Windows default application. This backend does not open attachments or add a server/storage table.

New production class creation accepts trimmed canonical strings `7`, `8`, `9`, `10` only. Hannah's grade radio buttons must send those exact values; prefixes such as `Grade 10` are not coerced. Existing historical strings remain readable and are not rewritten. Deadlines remain DateTimeOffset/UTC; Manila UI AM/PM is presentation only. Fresh-service/context tests are persistence evidence, not proof of desktop restart.

Teacher grade writes remain the existing SaveDecisionAsync. Score loads Decision.FinalPoints when present, otherwise may prefill from AiSuggestedPoints, otherwise stays empty. Keep the original AI suggestion separately visible; use AvailableSuggestedPoints for nullable criterion scores and actual details.Criteria maxima. The UI derives percentages and saves raw final points/feedback. No history/percentage/AI columns are added.

Usage after AddTeacherData registration (normal PostgreSQL mode):

```csharp
var students = await services.GetRequiredService<IClassEnrollments>().ListAsync(classId, ct);
var assessments = await services.GetRequiredService<IAssessmentListQueries>()
    .ListAsync(classId, new AssessmentListQuery("oral", AssessmentSort.TitleAscending), ct);
var page = await services.GetRequiredService<IAssessmentRosterQueries>()
    .GetRosterAsync(assessmentId, new AssessmentRosterQuery(1, "Reyes", AttemptStatus.Submitted, RosterSort.NameAscending), ct);
var file = await services.GetRequiredService<IAssessmentMaterials>().GetAsync(assessmentId, materialId, ct);
// file.Content is passed to Hannah's safe temporary-file/default-application boundary.
```

The new capabilities do not add members to existing assessment/class/result interfaces. DevelopmentAssessments and PreviewTeacherData remain compilable through their original interfaces; preview query controls need separate Hannah coordination, not production preview registrations. No view, navigation, launcher or date/score control is changed here.

## Implemented registrations and ownership boundaries

AddTeacherData retains every existing registration and adds transient IClassEnrollments -> PostgresClassEnrollments, IAssessmentListQueries -> PostgresAssessments, IAssessmentRosterQueries -> PostgresAssessmentResults, and IAssessmentMaterials -> PostgresAssessmentMaterials. Existing IAssessments.ListAsync and IAssessmentResultReads.GetRosterAsync delegate to default unfiltered queries, preserving their signatures/default ordering. No existing implementer is forced to implement these separate capabilities. TeacherSession/context factory lifetimes and integrated setup behavior are preserved.

Implementation: `TeacherDesktopQueries.cs`, `AssessmentResults.cs`, `PostgresClassEnrollments.cs`, `PostgresAssessmentMaterials.cs`, `PostgresAssessments.cs`, `PostgresAssessmentResults.cs`, `PostgresClassSections.cs`, `DataRules.cs`, `TeacherDataServices.cs`. Regression coverage: `TeacherDesktopDataRevisionTests.cs` (input/default/DI/fixture cases), `TeacherDesktopDataPostgresTests.cs` (ownership/SQL/persistence cases), plus preserved baseline tests. Schema, import rules, attachment validation, grade saves and shared locking remain unchanged.

## Fictional data and preview note for Hannah

The evidence factory and the shared DevelopmentAssessments seed now use eleven explicitly fictional Filipino-style names in the supplied order: Althea Abad, Gabriel Aquino, Sofia Bautista, Miguel Cruz, Isabella Dela Cruz, Rafael Garcia, Andrea Lopez, Daniel Mendoza, Patricia Reyes, Joshua Santos, Maria Villanueva. Real evidence keeps 4/3/4 participation and stable external IDs/assessment-specific session IDs. DevelopmentAssessments is also used by PreviewTeacherData; only its names changed, preserving the preview's independent **8/1/2** distribution. Its second row is now Gabriel Aquino (in progress), and third/fourth rows Sofia Bautista/Miguel Cruz (submitted). No preview behavior or visual controls were redesigned.

See `fixtures/evidence/README.md` for exact CLI generation using persisted IDs. Existing global demo IDs with previous names intentionally reject a renamed import even for a fresh assessment; coordinate fresh disposable test identities/data, never database resets, migrations or identity-validation bypasses. Backend tests use isolated fictional external prefixes. No actual desktop restart, UI acceptance, attachment launch or Windows publication was performed.

## Proposed PR (prepare only; do not open)

Title: `feat: add teacher-scoped desktop data queries and persistence regressions`

**Completed:** Teacher-scoped class enrollment listing; literal title/name search and stable sort; roster filters/count semantics before pagination; authorized exact attachment content; canonical new Grades 7–10; Filipino demo names; deadline and repeated-score persistence regressions.

**Contract or files the other owner needs:** The provisional additive contracts/defaults and usage examples above, Application/TeacherDesktopQueries.cs and AssessmentRosterPage.FilteredTotalStudents. Hannah wires controls, resets Page on query changes, presents AI vs teacher scores, and owns safe temporary files/default-app launch. Xerxes owns integration, main-target PR merge coordination and release.

**Verification performed and result:** Independent backend automated verification PASS on December 10, 2026: 259/259 passed, 0 failed, 0 skipped; PostgreSQL 75/75 and non-database 184/184. This covers 233 previous baseline cases plus 26 revision cases. Database safety, restore, Debug compilation, dependency vulnerability audit and git diff validation PASS; all four projects report no vulnerable packages, including transitives. Test execution took 17.3 seconds; command completion took 17.7 seconds. The uploaded eighteen-file source archive was independently inspected with no blocking issue identified. The earlier Codex run (184 passed, 75 PostgreSQL skipped) remains historical and is distinct from this subsequent independent execution. See backend-verification.md for full provenance.

**Open dependencies:** Shared contract acknowledgment by Hannah and Xerxes; frontend integration and canonical grade choices; preview adapter compatibility with the new query controls; safe Windows attachment launching; actual desktop restart verification; combined manual acceptance; Windows x64 release verification. Independent backend automated verification is complete. No team acknowledgment or manual verification is claimed. No commit, push, PR creation or merge is included.
