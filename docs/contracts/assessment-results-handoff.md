# Backend foundation handoff — B01/B02

## Compatible shared contracts

`CreateAssessment` keeps its six-argument positional constructor and gains nullable init-only `ReusableRubricId`. Custom mode: nonempty Criteria and null ID. Saved mode: nonempty teacher-owned rubric ID and empty Criteria. `AssessmentLimits.ValidateRubricSelection` rejects empty/ambiguous selection; B03 must invoke it, authorize the saved rubric inside the creation workflow, validate individual and aggregate points, then copy criteria into fresh assessment-owned IDs. Do not trust a frontend copy or mutate a saved rubric when editing/deleting an assessment. Existing library contracts and implementation are unchanged. The older README recipe (frontend supplies criteria) remains custom mode; saved-by-ID mode uses the new property.

`IAssessments`, `IAssessmentResults`, `IReusableRubrics`, authentication, class sections, deletion, TeacherSession, TeacherRequestException, context/mappings, lock and test fixture remain unchanged. Existing consumers/implementers retain constructor and interface compatibility. A separate `IAssessmentDetails.GetAsync` capability avoids adding a required member to teammate implementations of IAssessments. `AssessmentDetails` includes summary, assessment-owned criterion ID/position/name/description/max points, immutable question ID/position/text and material ID/name/content type/byte length. Sort criteria and questions by position in B04. Summary/detail metadata queries must project metadata without loading content bytes; file download/retrieval can be added as a separate capability when needed.

`IAssessmentEvidenceImport.ImportAsync(selectedAssessmentId, EvidencePackage, cancellationToken)` is a typed B05 contract. `EvidenceImportOutcome` returns Rejected/Unchanged/Imported, session counts and location-based validation errors. The structural parser is database-independent. No detail/import service is registered until implemented; there are no placeholder runtime services.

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

Next stage: B03–B04 assessment creation and list/detail/edit services, after independent review of B01–B02. Then implement B05 intake against this contract and ratify unresolved policies. Do not replace transactional deletion as the advanced capability. No commits, pushes, merges, database resets or B03–B10 implementations are included.
