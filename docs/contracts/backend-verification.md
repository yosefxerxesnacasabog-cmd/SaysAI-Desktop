# Backend verification record — B01–B09

Branch: `feature/assessment-results-backend`. Stage 4 starting/current HEAD: `b82c23d57f8e0344f06e09cf948950a7332aacf0`. The working tree was clean at inspection. B08–B09 changes are uncommitted; this document does not claim a new commit exists.

The independently verified incoming baseline was 206 cases (160 non-database, 46 PostgreSQL) at b82c23d. The completed B08–B09 working tree now has the independent verification results below, supplied by the project owner from the configured PowerShell session. This documentation update did not rerun the suite.

## Independent backend verification — December 10, 2026

**B01–B09 functional backend verification: PASS.**

| Check / measurement | Independent result |
| --- | --- |
| Database safety configuration | PASS |
| Dependency restore | PASS |
| Debug solution compilation | PASS |
| Automated tests | 233 total, 233 passed, 0 failed, 0 skipped |
| PostgreSQL integration tests | 65 passed |
| Non-database tests | 168 passed |
| Test execution duration | 23.0 seconds |
| Build and test command duration | 23.3 seconds |

Actual independent test command:

```powershell
dotnet test .\SaysAI.Teacher.slnx --configuration Debug --no-build --logger "console;verbosity=minimal"
```

All 206 baseline cases and 27 added cases passed, including all 65 real PostgreSQL integration tests. Backend automated acceptance is PASS. Manual desktop acceptance and published application acceptance remain separate and pending. Security remediation is tracked independently in the maintenance checkpoint below.

## Prior Codex authoring execution — historical reference

Executed from the repository root:

```powershell
git status --short
git branch --show-current
git log -1 --oneline
git diff --check
dotnet restore .\SaysAI.Teacher.slnx
dotnet build .\SaysAI.Teacher.slnx --configuration Debug --no-restore
dotnet test .\SaysAI.Teacher.slnx --configuration Debug --no-build --logger "console;verbosity=normal"
```

Test project: `tests/SaysAI.Teacher.Tests/SaysAI.Teacher.Tests.csproj`. The earlier December 10, 2026 Codex authoring run reported restore success; build success with **0 warnings, 0 errors**; **233 discovered, 168 passed, 0 failed, 65 skipped**. Those skips described that process's unavailable PostgreSQL configuration and are superseded for backend acceptance by the independent 233/233 passing run above. One Stage 3 DI assertion was strengthened to require the completed IAssessmentResults registration instead of expecting its intentional absence; no test case was removed or skipped by that change.

The authoring process lacked **both** SAYSAI_POSTGRES and SAYSAI_TEST_POSTGRES, so it executed no PostgreSQL tests and used no invented credentials or substitute database. Independent database safety verification is now PASS. For subsequent runs, confirm actual connection targets without printing connection strings/passwords: SAYSAI_POSTGRES -> `saysai_desktop_dev`; SAYSAI_TEST_POSTGRES -> `saysai_desktop_test`. Use only the test database for integration tests. The preserved fixture applies pending migrations and inserts isolated fictional records; it does not reset databases.

The new grading ownership/recheck queries were translated with the installed Npgsql provider using ToQueryString without connecting. This verifies SQL translation only, not database behavior, transaction races or persistence.

## Requirements and acceptance mapping

| Backend tasks / requirement | Automated coverage | Instructor scenario |
| --- | --- | --- |
| B01 contract, strict JSON, precision, UTC; B02 fictional fixtures/binding | EvidenceContractTests, EvidenceFixtureTests, EvidenceIntakeTests | AC-04/AC-05 supporting contracts |
| B03 aggregate persistence, ownership, material validation, restricted editing | AssessmentValidationTests, LearningMaterialValidationTests, AssessmentPostgresTests | AC-02 |
| B04 reusable rubric selection/copy independence/library privacy | TeacherServiceTests, AssessmentPostgresTests, public backend workflow | AC-03 |
| B05 atomic import, duplicate identity/evidence semantics, cross-assessment coordination | EvidencePostgresTests and pure intake cases | AC-05 |
| B06 full counts, 4/3/4 roster, 10/1 pages, reviewed-submitted semantics | EvidencePostgresTests and public backend workflow | AC-04 |
| B07 details-only/partial/submitted results, nullable AI, ordered evidence | EvidencePostgresTests and public backend workflow | AC-04/AC-06 |
| B08 authorization, submitted integrity, score/feedback validation, revisions/UTC | TeacherDecisionValidationTests, TeacherDecisionPostgresTests | AC-06 |
| B08 one review, evidence immutability, commit rollback and post-lock recheck | TeacherDecisionPostgresTests | AC-06/AC-08 |
| B09 register/sign-in -> class -> rubric -> assessment -> fixture import -> roster/result -> grade -> fresh read/reimport | BackendWorkflowTests.Public_teacher_workflow... | AC-01 through AC-06 backend integration |
| B09 preview cancellation, cascade/preservation, stale tokens and both grading/deletion orderings | BackendWorkflowTests plus existing deletion/rollback cases | AC-07/AC-08 |
| Shared-lock concurrency and cancellation | Concurrent grading, grade/import, grade/delete and commit-cancellation cases | AC-06/AC-07/AC-08 |

| Scenario | Backend implementation | Current automated verification | Manual desktop UI | Published Windows application |
| --- | --- | --- | --- | --- |
| AC-01 account access/validation/ownership | Implemented | PASS — independent automated suite | Pending team verification | B10 pending |
| AC-02 assessment creation/persistence/editing | Implemented | PASS — independent automated suite | Pending | B10 pending |
| AC-03 reusable library and independent copies | Implemented | PASS — independent automated suite | Pending | B10 pending |
| AC-04 roster/counts/pagination/unattempted details | Implemented | PASS — independent automated suite | Pending | B10 pending |
| AC-05 repeated imports/invalid references | Implemented | PASS — independent automated suite | Pending | B10 pending |
| AC-06 independent teacher decisions/AI preservation | Implemented | PASS — independent automated suite | Pending | B10 pending |
| AC-07 guarded preview/cancellation/cascade | Implemented | PASS — independent PostgreSQL suite | Pending | B10 pending |
| AC-08 transaction rollback | Implemented | PASS — independent PostgreSQL fault-injection suite | Pending | B10 pending |

The backend automated checks supporting AC-01–AC-08 passed; this does not mark the complete instructor-facing desktop or published-application scenarios accepted. No screenshots, manual desktop checks or release evidence were fabricated.

## Implementation decisions and limits

- Feedback is optional unbounded mapped PostgreSQL text, preserved exactly (null/empty/whitespace/Unicode), rejecting NUL/malformed Unicode. No new academic minimum or truncation is introduced.
- Explicit teacher-authorized saves upsert the same SessionId review. Immutable finalization was not specified, so this requested conservative policy requires team acknowledgment. There is no history/version table or optimistic editor-version token. Concurrent explicit saves serialize; the later save changes only the review.
- ReviewedAt is application UTC at microsecond precision and advances at least one microsecond over the prior review if necessary. This preserves existing deletion-token behavior under clock rollback/rapid saves. Imports cannot change review timestamps. A review attributed to another teacher is rejected; ownership transfer is not part of the approved workflow.
- Missing AI evaluation never blocks an intact submitted session. New UI code must use AvailableSuggestedPoints for unavailable-vs-zero display. Imported submitted evidence and populated AI fields remain conservatively immutable; correction/version workflows and shared-name changes are outside scope.
- The reusable-rubric library's aggregate-validation gap remains a coordinated follow-up. Assessment creation and grading enforce actual aggregate bounds; teammate-owned library behavior is unchanged.

## Maintenance checkpoint — security remediation PENDING

The independent dependency audit identified the existing **Microsoft.Extensions.Identity.Core 10.0.15** dependency as vulnerable. This is a separate maintenance checkpoint and does not change the recorded functional backend verification result.

| Finding | Recorded value |
| --- | --- |
| Advisory | [GHSA-47j5-f64q-w7xc / CVE-2026-136581](https://github.com/advisories/GHSA-47j5-f64q-w7xc) |
| Severity | Moderate; CVSS 6.5 |
| Affected functionality | ASP.NET Core Identity passkey attestation and assertion processing |
| Patched .NET 10 package version | 10.0.16 |
| Remediation status | PENDING — separate maintenance change |

The earlier supplemental restore also emitted NU1902 for this dependency. The desktop source uses password hashing; application-specific exploitability has not been established by this verification record. Coordinate applicability and remediation, then rerun restore, build, audit and the regression suite before closing this checkpoint. No application code, dependencies, migrations or tests were changed for this documentation update. A successful functional test run does not establish security remediation.

## Schema, handoff and release gate

All fourteen application tables, two existing migrations, foreign keys, numeric columns, cascade relationships and unique constraints remain unchanged. No migration was created, no database was reset, and no credential/permission change occurred. No student-facing/authentication, audio, transcription, AI integration, offline sync, audit-history or release-publication feature was added.

Use [assessment-results-handoff.md](assessment-results-handoff.md) for registrations, exact signatures, DTO examples, bounds, feedback/review policy, errors, refresh behavior, fixture IDs and shared-lock requirements. Keep AI suggestions separate from teacher decisions, derive Reviewed without changing Submitted, and display UTC instants in Asia/Manila.

Independent B01–B09 functional backend verification is complete: **233 passed, including 65 PostgreSQL integration tests**. Remaining gates before release: acknowledge review revision/timestamp policy; close the separate pending security-maintenance checkpoint; integrate frontend calls and bounded file reading; and exercise AC-01–AC-08 in the actual Avalonia desktop. B10 then verifies the Windows published artifact, runtime/database configuration, clean-machine launch and release evidence. Manual desktop acceptance and published application acceptance remain pending. B08–B09 do not publish or package the application. Commits/pushes/merges remain user-controlled.
