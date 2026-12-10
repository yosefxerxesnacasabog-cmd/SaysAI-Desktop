# SaysAI Desktop backend integration handoff — B01–B09

Teacher-only oral assessment services are implemented through final teacher decisions. The selected advanced capability remains transactional guarded assessment deletion. Backend implementation does not establish manual instructor acceptance or a published Windows release; see [backend verification](backend-verification.md).

## Composition and public contracts

Call `TeacherDataServices.AddTeacherData(connectionString)` through the existing composition root. Preserve the singleton TeacherSession and existing DbContext factory. These application interfaces resolve as transient services:

| Interface | Implementation / purpose |
| --- | --- |
| ITeacherAccounts | PostgresTeacherAccounts — registration, sign-in, sign-out |
| IClassSections | PostgresClassSections — owned class creation/listing |
| IReusableRubrics | PostgresReusableRubrics — owned library creation/list/detail |
| IAssessments, IAssessmentDetails | PostgresAssessments — create/list/restricted edit/details |
| IAssessmentEvidenceImport | PostgresAssessmentEvidenceImport — transactional evidence intake |
| IAssessmentResults, IAssessmentResultReads | PostgresAssessmentResults — complete result service and compatible read-only capability |
| IAssessmentDeletion | PostgresAssessmentDeletion — guarded preview/confirmation |

`IAssessmentResults` inherits IAssessmentResultReads and adds the completed decision writer. Both interfaces resolve normally; no staging adapter or placeholder writer remains. Their transient instances use the same singleton signed-in TeacherSession. A session/assessment ID supplied by the UI never establishes ownership.

```csharp
// IAssessments
Task<IReadOnlyList<AssessmentSummary>> ListAsync(Guid classSectionId, CancellationToken cancellationToken = default);
Task<AssessmentSummary> CreateAsync(Guid classSectionId, CreateAssessment request, CancellationToken cancellationToken = default);
Task<AssessmentSummary> EditAsync(Guid assessmentId, EditAssessment request, CancellationToken cancellationToken = default);
// IAssessmentDetails
Task<AssessmentDetails> GetAsync(Guid assessmentId, CancellationToken cancellationToken = default);
// IAssessmentEvidenceImport
Task<EvidenceImportOutcome> ImportAsync(Guid assessmentId, EvidencePackage package, CancellationToken cancellationToken = default);
// IAssessmentResultReads, also available through IAssessmentResults
Task<AssessmentRosterPage> GetRosterAsync(Guid assessmentId, int page, CancellationToken cancellationToken = default);
Task<StudentAssessmentResult> GetAsync(Guid assessmentId, Guid studentId, CancellationToken cancellationToken = default);
// IAssessmentResults
Task<TeacherDecision> SaveDecisionAsync(Guid sessionId, SaveTeacherDecision request, CancellationToken cancellationToken = default);
```

## Assessment creation and immutable configuration

The existing six-argument CreateAssessment constructor is preserved. Choose **one** rubric mode: nonempty custom Criteria with null ReusableRubricId, or empty Criteria with a selected owned reusable rubric ID. The backend authorizes the library reference and copies ordered values into fresh assessment-owned criterion IDs. No mutable library links are created.

```csharp
CreateAssessment custom = new(
    "Plant explanation", "Explain sunlight and growth.",
    new DateTimeOffset(2026, 12, 11, 17, 0, 0, TimeSpan.FromHours(8)),
    [new("Understanding", "Explains the concept", 10m), new("Clarity", "Organizes the answer", 5m)],
    [new("How do plants use sunlight?")],
    [new("notes.txt", "text/plain", System.Text.Encoding.UTF8.GetBytes("Fictional learning notes."))]);
AssessmentSummary created = await assessments.CreateAsync(ownedClassId, custom, cancellationToken);
CreateAssessment saved = custom with { Criteria = [], ReusableRubricId = selectedOwnedRubricId };
AssessmentSummary copied = await assessments.CreateAsync(ownedClassId, saved, cancellationToken);
AssessmentDetails details = await assessmentDetails.GetAsync(created.Id, cancellationToken);
```

Title is required (max 160 UTF-16 units); description and question text must be nonblank. At least one question and criterion are required. Criterion names have max 120 units; criterion descriptions are required. Text is not truncated and must be valid PostgreSQL text. Positive decimal maxima and their aggregate must fit numeric(10,2), <= 99,999,999.99, with no rounding of invalid input. Assessment creation validates a copied library total even though the existing library's aggregate-validation gap remains a coordinated follow-up.

Deadlines are supplied timezone-aware values, normalized to UTC, and may already be past. Listing sorts by Deadline, Title, Id ascending under database collation and returns Summary (Id/ClassSectionId/Title/Description/Deadline). Owned empty classes return an empty list. Details contain summary plus criterion Id/Position/Name/Description/MaxPoints, question Id/Position/Text, and material Id/FileName/ContentType/ByteLength. Criteria/questions sort by Position then Id; materials by FileName then Id. Metadata queries calculate byte length in SQL without loading content arrays. EditAssessment accepts **only description and deadline** and preserves all other configuration/evidence.

Materials may be omitted as an empty collection; entries cannot be empty/null. PDF, DOCX, PPTX and UTF-8 TXT use their matching canonical MIME types. Actual inclusive limits are 10,485,760 bytes per file and 52,428,800 total. Filenames are metadata, max 255 units, with no path/control/invalid Unicode characters. Declared application/octet-stream is accepted only after extension/content checks agree, then canonical MIME is stored. PDF headers, bounded Office ZIP/XML package structure, and strict UTF-8 text are checked; this is not a renderer or malware scanner. Office caps are 4096 entries, 262,144 bytes/characters per scanned package-metadata XML, and 10,485,760 for main XML. Archives are not extracted; DTDs, ambiguous paths/entries and macros are rejected. MIME parameters and UTF-16 TXT are not accepted; send the canonical MIME and convert text to UTF-8. The exact validated snapshot is stored unchanged.

## Evidence intake and fixture binding

The frontend must bound file reading to 10,485,760 actual bytes, using at most limit + 1 bytes to detect overflow even when metadata is wrong. Do not read an unbounded file first. Decode strict UTF-8; an optional BOM may be removed after counting its bytes. Call the existing strict parser before import:

```csharp
EvidenceParseResult parsed = EvidencePackageParser.Parse(json); // json was obtained by bounded reading
if (!parsed.IsValid) { /* display parsed.Errors */ return; }
EvidenceImportOutcome outcome = await importer.ImportAsync(selectedAssessmentId, parsed.Package!, cancellationToken);
if (outcome.Status == EvidenceImportStatus.Rejected) { /* display outcome.Errors */ return; }
AssessmentRosterPage roster = await results.GetRosterAsync(selectedAssessmentId, 1, cancellationToken);
```

Parse rejects unknown/duplicate properties, numeric/unknown enums, unsupported versions, missing fields, invalid timestamps/points/identifiers and teacher-review/ownership injection. Typed intake repeats structural validation and counts canonical encoded JSON with a capped stream. Canonical escaping can make typed input larger than raw UTF-8 JSON. All required and optional evidence text rejects NUL and malformed Unicode. Parsing alone proves neither database authorization nor successful persistence.

Rejected returns actionable JSON record paths and zero write counts; any invalid record rejects the whole package. Imported means committed changes, including possible enrollment-only changes. Unchanged means no data writes. CreatedSessions/UpdatedSessions/UnchangedSessions count actual sessions, not null-session enrollments. Refresh roster/results after either successful outcome. Never display partial success or success before the awaited operation returns.

External student IDs/names compare ordinally without trimming or case folding. A conflicting global name/identity is rejected, never overwritten. Enrollment is created when missing; null sessions and omitted students preserve existing attempts. Sessions have globally unique external IDs and one attempt per student/assessment. Suggested scores must reference assessment-owned criteria and fit their maxima. A supplied AI total must equal the supplied score sum and fit the rubric; absent AI totals remain unavailable. Submitted intake requires saved Student answers but permits incomplete AI evaluation.

Timestamp instants normalize to UTC and truncate sub-microsecond ticks before persistence/equality. Identical semantic repeats, including formatting/order/offset differences, preserve identities and reviews. InProgress may append later transcript positions, add criteria, fill null criterion evidence/summary/total, or submit. Existing turns/points and populated summary/total/evidence cannot be replaced or omitted. Submitted evidence is immutable except for exact repeats. These conservative policies have no correction/version API. See [evidence v1](evidence-package-v1.md) for exact comparison/locking rules.

Bind the existing fixture generator using `details.Assessment.ClassSectionId`, `details.Assessment.Id`, and the matching persisted criterion IDs (Understanding 10 / Clarity 5 for the demo). Never use library positions or invented IDs. Eleven fictional students retain 4/3/4 participation; session IDs are assessment-specific and reproducible, and student IDs remain stable. All 17 variants are documented in [fixture README](../../fixtures/evidence/README.md). Tests isolate scenarios with unique fictional student prefixes.

## Roster and individual result presentation

Roster pages start at **1**, use fixed size **10**, and order by student Name then internal Id. Invalid nonpositive pages throw a field error. Beyond-last pages return empty rows, the requested Page, and full Counts/TotalStudents; overflow-safe arithmetic supports int.MaxValue. The class enrollment roster includes unattempted students; other assessments' evidence never changes its counts. Counts and rows use a consistent RepeatableRead snapshot. The fixture yields 10/1 rows and global NotAttempted=4, InProgress=3, Submitted=4.

Reviewed requires **Submitted plus a teacher review**. It remains a separate indicator; reviewed students stay in Submitted counts. Queries do not load transcript/AI evidence/material bytes for the roster.

GetAsync verifies assessment ownership and student enrollment. NotAttempted returns identity/status, null session/timestamps/AI/decision, and empty transcript/rubric. InProgress exposes actual partial evidence without invented submission/finality. Submitted exposes actual transcript, ordered criteria, available AI evidence and a separate TeacherDecision. Transcript order follows Position; criterion order follows assessment Position then Id. Read queries do not modify evidence or load unrelated students/material bytes.

Use `RubricResult.AvailableSuggestedPoints` for nullable display: null is **unavailable**, while zero is a genuine imported score. CriterionId and HasSuggestedPoints are also supplied. The original four-argument constructor and nonnullable SuggestedPoints property remain compatible, but new UI code must not use that legacy scalar alone for missing scores. Do not supply a zero fallback for absent AI totals or summaries. Show AI suggested points and final teacher points separately.

## Final teacher decisions (B08)

```csharp
var results = services.GetRequiredService<IAssessmentResults>();
if (result.Student.Status != AttemptStatus.Submitted || result.SessionId is null) return;
TeacherDecision decision = await results.SaveDecisionAsync(
    result.SessionId.Value,
    new SaveTeacherDecision(8.75m, "Independent teacher assessment."),
    cancellationToken);
StudentAssessmentResult refreshed = await results.GetAsync(assessmentId, studentId, cancellationToken);
AssessmentRosterPage refreshedRoster = await results.GetRosterAsync(assessmentId, currentPage, cancellationToken);
```

Enable grading only for Submitted with a real session. Backend checks are authoritative: current ownership, matching session/assessment/class/enrollment, valid submission timestamps, HasSavedAnswers and actual nonblank Student answer evidence are rechecked under the assessment lock. Missing AI scores/summary do **not** prevent independent grading. No session is created during grading.

FinalPoints must be >= 0, <= the actual persisted assessment rubric sum, <= 99,999,999.99 and have at most two meaningful decimal places. No invalid value is rounded. Empty/invalid/excessive rubric configurations are rejected. Display earned / maximum points and optionally derive percentage; no percentage is stored.

Feedback is **optional** nullable PostgreSQL text with no mapped application length limit or new academic minimum. Null, empty string, whitespace, line endings and valid Unicode are preserved exactly; no trimming/normalization/truncation. NUL and malformed Unicode are rejected with Field=Feedback. Feedback never overwrites AI summary, criterion evidence, transcript or suggested scores.

The contract is silent about immutable finalization, so the Stage 4 requested conservative policy is a **one-record upsert for explicit teacher-authorized saves**, requiring team acknowledgment. Revisions update the same TeacherReview keyed by SessionId, with no history table. The latest serialized explicit save controls only that review; no optimistic draft-version conflict check is introduced. An existing review attributed to a different teacher is rejected pending any future ownership-transfer policy.

ReviewedAt is generated by the application in UTC and truncated to microseconds. Every explicit save, including identical re-saves, advances it. If clock rollback or a rapid save would produce an equal/earlier instant, use the prior stored instant plus one microsecond; this logical ordering may be ahead of wall-clock time after a clock rollback. An unadvanceable stored maximum timestamp is rejected. This keeps the existing deletion token's review-timestamp comparison meaningful without changing deletion policy. Imported timestamps cannot control review time.

The writer tracks/modifies **only TeacherReview**. Session status remains Submitted, original AI/evidence/configuration remain unchanged, and roster/result reads expose Reviewed and Decision after commit. Await the save before showing success; after success refresh the result and current roster page. On a field error show the error and retain the last persisted decision; keep unsaved editor drafts separate. On cancellation/unexpected failure do not show an uncommitted result as saved.

## Transactions, errors and deletion

Assessment creation uses one RepeatableRead write transaction, locks the owned class/library parents FOR SHARE and copies a consistent rubric snapshot. Detail/roster/result reads use coherent RepeatableRead snapshots. Imports use one READ COMMITTED transaction, the owned-assessment lock and sorted transaction-scoped advisory locks for shared external identities; state is read after those locks. Expected unique conflicts roll back the entire transaction and return `uniqueConflict:23505`; no aborted transaction is reused or automatically retried.

Decision saving first finds a candidate assessment through an ownership-scoped session lookup, starts one explicit READ COMMITTED transaction, acquires `LockOwnedAssessmentAsync`, then rechecks session ownership/enrollment/eligibility and actual rubric bounds. Only then does it upsert/reload/commit the review. A pre-lock lookup never authorizes a deleted or changed session. Concurrent grades serialize into one review. Concurrent imports and edits use the same lock; deletion may win and make grading unavailable, or grading may win and invalidate a stale deletion token. Unexpected failures propagate; failed writes/cancellation roll back without a successful response.

PreviewAsync returns answered count and ImpactToken without deleting. Abandoning the preview performs no write. ConfirmAsync must receive the returned preview only after explicit teacher confirmation. A new preview means impact changed and requires reconfirmation; null means deletion committed. Teacher review timestamps are already in the existing impact token, so new/revised reviews invalidate stale previews. Confirmation cascades assessment-owned evidence/reviews but preserves students, enrollments, reusable rubrics and unrelated assessments. No deletion-policy redesign is included.

Show TeacherRequestException.Message with its optional Field (`sessionId`, `FinalPoints`, `Feedback`, `Criteria`, etc.). Inaccessible/nonexistent references share unavailable errors. Import errors instead use EvidenceValidationError.Path/Code/Message. Keep credentials/raw database exceptions out of UI messages. Cancellation and unexpected infrastructure failures propagate and must not become success notifications.

Present backend UTC timestamps as Asia/Manila local time in the UI. Public signatures and DTO constructors are unchanged. Complete backend verification commands, actual authoring results, acceptance mapping and B10 gates are recorded in [backend verification](backend-verification.md); PostgreSQL execution and manual/release acceptance remain separate.
