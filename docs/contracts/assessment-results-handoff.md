# Assessment backend handoff — B01–B04

## Compatible shared contracts

`CreateAssessment` keeps its six-argument positional constructor and gains nullable init-only `ReusableRubricId`. Custom mode: nonempty Criteria and null ID. Saved mode: nonempty teacher-owned rubric ID and empty Criteria. `AssessmentLimits.ValidateRubricSelection` rejects empty/ambiguous selection; B03 must invoke it, authorize the saved rubric inside the creation workflow, validate individual and aggregate points, then copy criteria into fresh assessment-owned IDs. Do not trust a frontend copy or mutate a saved rubric when editing/deleting an assessment. Existing library contracts and implementation are unchanged. The older README recipe (frontend supplies criteria) remains custom mode; saved-by-ID mode uses the new property.

`IAssessments`, `IAssessmentResults`, `IReusableRubrics`, authentication, class sections, deletion, TeacherSession, TeacherRequestException, context/mappings, lock and test fixture remain unchanged. Existing consumers/implementers retain constructor and interface compatibility. A separate `IAssessmentDetails.GetAsync` capability avoids adding a required member to teammate implementations of IAssessments. `AssessmentDetails` includes summary, assessment-owned criterion ID/position/name/description/max points, immutable question ID/position/text and material ID/name/content type/byte length. Sort criteria and questions by position in B04. Summary/detail metadata queries must project metadata without loading content bytes; file download/retrieval can be added as a separate capability when needed.

`IAssessmentEvidenceImport.ImportAsync(selectedAssessmentId, EvidencePackage, cancellationToken)` is a typed B05 contract. `EvidenceImportOutcome` returns Rejected/Unchanged/Imported, session counts and location-based validation errors. The structural parser is database-independent. B03–B04 now registers the assessment/detail services below; evidence import remains an unregistered contract. There are no placeholder runtime services.

Frontend flow: B03/B04 create assessment -> obtain persisted class/assessment/criterion IDs through details -> bind fixture or external JSON -> call parser -> display actionable errors -> B05 importer -> refresh roster after committed outcome. A valid parser result alone must never produce a success notification for persistence. Teacher review continues through `SaveTeacherDecision`, never the evidence package.

## Fixture and roster acceptance support

The generator in `fixtures/evidence` is a fictional template, not an import-ready production file. Supply application-generated IDs after creating an assessment with two criteria (Understanding maximum 10 and Clarity maximum 5 are suitable). Binding only checks distinct nonempty UUIDs; B05 checks actual identity/ownership/rubric bounds. Dataset: eleven students, four null sessions, three InProgress, four Submitted. B06 roster expectation: page 1 has 10 rows and page 2 has 1 row, with global participation counts 4/3/4. Deterministic roster ordering needs B06 agreement (for example student name then internal ID); fixture wire order must not dictate query order.

## Traceability and boundaries

| Requirement | Foundation artifact / verification | Later verification |
| --- | --- | --- |
| B01 versioned contract, enum/JSON security, UTC | EvidenceContracts, EvidencePackageParser, EvidencePackageValidator; EvidenceContractTests | Real external-file workflow B05/B06 |
| B01 assessment/rubric/detail integration | Assessments, AssessmentDetails, AssessmentLimits; selection/compatibility tests | Persistence/copy/private ownership B03–B04 |
| B01 atomicity, conflicts, semantic repeat and forward state | evidence-package-v1 processing contract | Transaction/concurrency tests B05 |
| B02 fictional 11, 4/3/4, partial evidence, variants, binding | EvidenceFixtureFactory; EvidenceFixtureTests | Intake scenarios B05, 10/1 roster B06 |
| Shared points/material/teacher-decision rules | approved-business-rules, shared limits | Byte validation B03, score bounds/reviews B05 and later |
| Existing backend/regression | Existing TeacherServiceTests unchanged | PostgreSQL tests require verified disposable connection |
| M1 foundation | Contracts, fixtures, documented conservative policies and tests | Team review; not instructor AC-02–AC-08 acceptance |

Next stage after B03–B04 review and PostgreSQL verification: B05 intake against the evidence contract, with unresolved policies ratified first. Transactional deletion remains the advanced capability. B05–B10 are not implemented here.

## B03–B04 implemented services (M2)

`TeacherDataServices.AddTeacherData` registers `IAssessments` and `IAssessmentDetails` as transient `PostgresAssessments` services, using the existing DbContext factory and singleton TeacherSession. Resolve both from the existing application service provider. All operations require sign-in and enforce ownership in the backend. Existing public DTO constructors/interfaces are unchanged.

```csharp
// IAssessments
Task<IReadOnlyList<AssessmentSummary>> ListAsync(Guid classSectionId, CancellationToken cancellationToken = default);
Task<AssessmentSummary> CreateAsync(Guid classSectionId, CreateAssessment request, CancellationToken cancellationToken = default);
Task<AssessmentSummary> EditAsync(Guid assessmentId, EditAssessment request, CancellationToken cancellationToken = default);
// IAssessmentDetails
Task<AssessmentDetails> GetAsync(Guid assessmentId, CancellationToken cancellationToken = default);
```

Custom criterion example (local file reading belongs to the UI boundary, not these services):

```csharp
CreateAssessment custom = new(
    "Plant explanation", "Explain how sunlight supports growth.",
    new DateTimeOffset(2026, 12, 11, 17, 0, 0, TimeSpan.FromHours(8)),
    [new("Understanding", "Explains the concept", 10m), new("Clarity", "Organizes the answer", 5m)],
    [new("How do plants use sunlight?")],
    [new("notes.txt", "text/plain", System.Text.Encoding.UTF8.GetBytes("Explain light and growth."))]);
AssessmentSummary created = await assessments.CreateAsync(ownedClassId, custom, cancellationToken);
AssessmentDetails details = await assessmentDetails.GetAsync(created.Id, cancellationToken);
```

Saved rubric example:

```csharp
CreateAssessment saved = custom with { Criteria = [], ReusableRubricId = selectedOwnedRubricId };
AssessmentSummary copied = await assessments.CreateAsync(ownedClassId, saved, cancellationToken);
```

Use `IReusableRubrics.ListAsync/GetAsync` for the signed-in teacher's picker/preview, then pass the selected ID with empty Criteria. The backend checks ownership again and copies names/descriptions/points in source position order into fresh assessment-owned IDs at positions 1..N. No mutable links or changes to the library are made. For a custom rubric, pass nonempty Criteria and null ReusableRubricId. Selecting both or neither is rejected. Individual and aggregate maxima must fit 99,999,999.99 with up to two meaningful decimal places; no rounding. The existing library aggregate-total gap remains a coordinated follow-up; assessment creation rejects an excessive saved total.

Summary fields: Id, ClassSectionId, Title, Description, Deadline. List is a read-only single-statement owned-class projection, ordered by Deadline ascending, Title ascending under the database collation, then Id ascending. An owned empty class returns an empty list; inaccessible or missing classes produce the same unavailable error.

Details contain the summary, criterion Id/Position/Name/Description/MaxPoints, question Id/Position/Text, and material Id/FileName/ContentType/ByteLength. Criteria/questions sort by Position then Id; materials by FileName then Id (no material-position column exists). IDs remain stable across reads/edits. Material length is computed in SQL; content byte arrays and student evidence are not loaded in list/detail queries. Bind evidence fixtures with `details.Assessment.ClassSectionId`, `details.Assessment.Id`, and the corresponding **persisted** `details.Criteria` IDs, never IDs invented by the UI or reusable-library positions. The fixture's example rubric is Understanding 10 / Clarity 5.

Configuration requires a nonblank trimmed title (max 160 UTF-16 units), description, at least one nonblank question, and at least one valid criterion. Criterion names have max 120 units; descriptions/question text map to unbounded PostgreSQL text and must be nonblank. Text rejects NUL/invalid Unicode. Collections/entries must not be null; Materials may be empty. These required descriptions follow the existing library/teacher-input convention; no academic minimum length or grading scale is added. No silent truncation is performed. Deadline must be supplied (default is rejected), normalizes to UTC, and **may be past** on creation or edit. PostgreSQL timestamps have microsecond precision; responses reload stored values. Frontend converts the returned UTC instant to Asia/Manila for display.

## Material intake policy

Actual byte lengths enforce inclusive 10,485,760-byte individual and 52,428,800-byte aggregate limits. Zero bytes are rejected. Caller memory is copied before content validation and that same snapshot is stored, preventing subsequent buffer changes from altering validated bytes. The size helper is also independently tested without allocating repeated large files.

| Extension | Canonical stored MIME | Content checks |
| --- | --- | --- |
| .pdf | application/pdf | Starts at byte zero with a PDF 1.0–1.7 or 2.0 header and line ending |
| .docx | application/vnd.openxmlformats-officedocument.wordprocessingml.document | ZIP, content-types override, internal office-document root relationship, Word main XML |
| .pptx | application/vnd.openxmlformats-officedocument.presentationml.presentation | ZIP, content-types override, internal office-document root relationship, presentation main XML |
| .txt | text/plain | Strict UTF-8, optional UTF-8 BOM; no binary/control characters except tab, LF, form feed and CR |

Extensions and MIME comparisons are case-insensitive. Exact supported MIME strings are accepted; MIME parameters are not supported in this stage (send `text/plain`, with UTF-8 bytes). `application/octet-stream` is accepted only when extension **and actual format validation** agree; the canonical detected MIME is stored. Incompatible MIME types/extensions fail. UTF-16 TXT must be converted to UTF-8 by the caller. Filenames are trimmed metadata, max 255 units, with no path separators, colon, controls or invalid Unicode; they are never opened as filesystem paths.

Office checks use built-in ZIP/XML readers, no external parser or extraction. Technical resource caps: at most 4096 entries, each scanned package metadata XML part at most 262,144 bytes/characters, and main XML at most 10,485,760 bytes/characters. Main XML is streamed to verify well-formedness; other archive parts are not decompressed. Reject duplicate/case-ambiguous entry names, traversal paths, macro-enabled declarations/vbaProject.bin, external main-document relationships and prohibited DTDs. Transitional and Strict main-document namespaces are supported. XML external resolution is disabled. These are proportionate format checks and resource limits, not a complete Office/PDF conformance check or malware scanner. No content, macro or embedded object is executed; no preview/download feature is added.

## Transactions, edits and errors

Creation validates the local configuration before database access, then begins one RepeatableRead transaction. It locks the owned class `FOR SHARE`, resolves/locks an owned saved rubric `FOR SHARE` if selected, reads a consistent criteria snapshot, saves the complete aggregate once, reloads stored summary values and commits before returning. Any validation/save/commit/cancellation failure leaves no successful partial result. Future class/rubric ownership updates or deletes must respect these parent-row locks; future rubric-edit operations must coordinate on the rubric parent. No automatic retries mask concurrency/infrastructure failures.

Details use a RepeatableRead transaction for a coherent authorized aggregate snapshot, including during concurrent deletion. They do not acquire write locks or modify records. Listing uses one statement/snapshot.

`EditAsync` accepts only `new EditAssessment(description, deadline)`. It begins a transaction, acquires `LockOwnedAssessmentAsync`, reads the owned record under the lock, changes only Description/Deadline, saves/reloads and commits before returning. It preserves identity, title, class, questions, criterion IDs, material bytes, sessions, AI evidence and teacher reviews. It serializes with the existing deletion protocol and future intake. An elapsed deadline does not lock editing.

Catch `TeacherRequestException` to show its Message beside its optional Field (for example `Title`, `Questions[0].Text`, `Criteria[1].MaxPoints`, `Materials[0].Content`, `ReusableRubricId`, `classSectionId`, `assessmentId`). Do not distinguish nonexistent from foreign records in the UI. Cancellation and infrastructure failures propagate; do not show a success notification before the awaited method returns. Keep credentials and raw database exceptions out of user-facing messages. Database-backed evidence import/result/review services remain later-stage work; do not resolve their unregistered contracts yet.

## B03–B04 verification traceability

| Requirement | Automated coverage | Acceptance boundary |
| --- | --- | --- |
| Authentication/configuration/precision/aggregate limit | AssessmentValidationTests; invalid-creation and maximum-total PostgreSQL cases | UI validation/workflow still requires manual verification |
| Complete custom aggregate, fresh context, stable metadata IDs | Custom_aggregate_persists_all_supported_materials_and_details_are_metadata_only | Backend support for AC-02; no claim of full instructor acceptance |
| Class list, empty class, deterministic order, ownership/missing references | List_is_empty...; Foreign_and_nonexistent... | UI class selection/list flow still separate |
| Saved rubric ownership, independent copies/order/values, library preservation | Saved_rubric_copies...; Foreign_missing_and_excessive... | Backend rubric-reuse support; manual selection flow separate |
| Material format/MIME/bytes/size rules | LearningMaterialValidationTests; custom aggregate persistence | Format checks have the documented technical limits |
| Restricted editing, evidence/review preservation, deletion compatibility | Edit_preserves...; Saved_rubric_copies... | Backend support for AC-03; manual edit workflow remains separate |
| Atomic creation/edit rollback, lock coordination | Failed_create_commit...; Failed_edit_commit...; Edit_waits_for_the_shared_assessment_write_lock | Real PostgreSQL execution required |

All 83 existing cases are preserved. This implementation adds 63 cases (53 database-independent, 10 real PostgreSQL integration). In the Codex process on December 10, 2026, both connection variables were unavailable: restore/build succeeded with 0 warnings/errors; 146 discovered tests yielded 128 passed, 0 failed, 18 skipped (8 baseline + 10 new PostgreSQL). No database was substituted, reset or accessed. PostgreSQL verification and manual UI scenarios remain pending; run the documented solution test command after verifying both dedicated database targets.
