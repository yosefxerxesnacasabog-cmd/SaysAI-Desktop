# Backend verification record — B01–B09

Branch: `feature/assessment-results-backend`. Stage 4 started at `b82c23d57f8e0344f06e09cf948950a7332aacf0`; the completed teacher-decision/backend integration implementation is committed as `1c69910ca6734958d14958bce90466ab6b97b575`. The targeted security-maintenance change starts from that clean HEAD and remains uncommitted; no security-remediation commit is claimed.

The independently verified incoming Stage 4 baseline was 206 cases (160 non-database, 46 PostgreSQL) at b82c23d. The completed B08–B09 implementation has the independent verification results below, supplied by the project owner from the configured PowerShell session. These are the pre-security-patch functional results; post-patch verification is recorded separately in the maintenance checkpoint.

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

All 206 baseline cases and 27 added cases passed, including all 65 real PostgreSQL integration tests. Pre-security-patch backend automated acceptance is PASS. Manual desktop acceptance and published application acceptance remain separate and pending. Security remediation and post-patch regression verification are tracked independently below.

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

| Scenario | Backend implementation | Independent B01–B09 automated verification (pre- and post-security-patch) | Manual desktop UI | Published Windows application |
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

## Maintenance checkpoint — targeted Identity security patch — PASS

December 10, 2026: the direct Microsoft.Extensions.Identity.Core reference in `src/SaysAI.Teacher.Data/SaysAI.Teacher.Data.csproj` is updated from **10.0.15 to 10.0.16**. The fix, vulnerability audit and subsequent independent post-patch PostgreSQL regression verification are **PASS**. The pending independent regression gate is **CLOSED**. The separate pre-patch and post-patch runs both passed all 233 tests; the pre-patch record above and post-patch record below retain each run's provenance.

| Finding | Recorded value |
| --- | --- |
| Advisory | [GHSA-47j5-f64q-w7xc / CVE-2026-136581](https://github.com/advisories/GHSA-47j5-f64q-w7xc) |
| Severity | Moderate; CVSS 6.5 |
| Affected functionality | ASP.NET Core Identity passkey attestation and assertion processing |
| Patched .NET 10 package version | 10.0.16 |
| Dependency remediation | APPLIED — direct reference and resolved Identity package are 10.0.16 |
| Solution vulnerability audit | PASS — no vulnerable packages reported across all four solution projects, including transitive dependencies |
| Independent post-patch PostgreSQL regression | PASS — 65/65; gate CLOSED |
| Targeted security maintenance checkpoint | PASS |

Source inspection confirms the application registers `IPasswordHasher<TeacherAccount>` / `PasswordHasher<TeacherAccount>` and uses HashPassword/VerifyHashedPassword, preserving the existing SuccessRehashNeeded handling. No passkey, WebAuthn, attestation/assertion processing, UserManager or SignInManager usage was found in application/test code. This is a source-usage assessment, not a comprehensive security certification. No authentication architecture, password policy, hasher options, stored password hashes or database records were changed.

### Exact dependency resolution

The repository uses direct PackageReference versions, not central package management. No inherited Directory.Packages.props/Directory.Build.props/targets affecting package management and no packages.lock.json files were found; no lock file was created. All target frameworks remain net10.0. EF Core references remain 10.0.15 and Npgsql.EntityFrameworkCore.PostgreSQL remains 10.0.4; other direct references are unchanged.

Identity.Core 10.0.16 requires KeyDerivation, Diagnostics, Logging and Options 10.0.16. Restore necessarily advances their compatible transitive dependencies. The resolved asset inventories were compared before/after and every changed package was confirmed reachable from Identity.Core's dependency graph. Data, Desktop and Tests resolve the same changes; Application has no package version changes.

| Resolved package | Before | After |
| --- | --- | --- |
| Microsoft.Extensions.Identity.Core (direct) | 10.0.15 | 10.0.16 |
| Microsoft.AspNetCore.Cryptography.KeyDerivation | 10.0.15 | 10.0.16 |
| Microsoft.AspNetCore.Cryptography.Internal | 10.0.15 | 10.0.16 |
| Microsoft.Extensions.Diagnostics | 10.0.15 | 10.0.16 |
| Microsoft.Extensions.Diagnostics.Abstractions | 10.0.15 | 10.0.16 |
| Microsoft.Extensions.Logging | 10.0.15 | 10.0.16 |
| Microsoft.Extensions.Logging.Abstractions | 10.0.15 | 10.0.16 |
| Microsoft.Extensions.Options | 10.0.15 | 10.0.16 |
| Microsoft.Extensions.Options.ConfigurationExtensions | 10.0.15 | 10.0.16 |
| Microsoft.Extensions.Configuration | 10.0.15 | 10.0.16 |
| Microsoft.Extensions.Configuration.Abstractions | 10.0.15 | 10.0.16 |
| Microsoft.Extensions.Configuration.Binder | 10.0.15 | 10.0.16 |
| Microsoft.Extensions.DependencyInjection | 10.0.15 | 10.0.16 |
| Microsoft.Extensions.DependencyInjection.Abstractions | 10.0.15 | 10.0.16 |
| Microsoft.Extensions.Primitives | 10.0.15 | 10.0.16 |

### Earlier Codex post-patch verification — historical reference

The earlier Codex run executed the following from the repository root; its PostgreSQL skips are historical and are superseded for maintenance closure by the subsequent independent run below:

```powershell
git diff --check
dotnet restore .\SaysAI.Teacher.slnx
dotnet build .\SaysAI.Teacher.slnx --configuration Debug --no-restore
dotnet test .\SaysAI.Teacher.slnx --configuration Debug --no-build
dotnet list .\SaysAI.Teacher.slnx package --vulnerable --include-transitive
```

- Whitespace check and restore: PASS.
- Debug build: PASS, 0 warnings, 0 errors.
- Existing suite: **233 total, 168 passed, 0 failed, 65 PostgreSQL tests skipped**. Both database variables were unavailable in that Codex process; no substitute database or credentials were used. All repository tests were unchanged.
- Vulnerability audit: PASS, no vulnerable packages reported for Application, Data, Desktop or Tests against the configured sources, including nuget.org. GHSA-47j5-f64q-w7xc is no longer reported for the resolved Identity dependency. No NuGet warning/audit suppression was introduced.
- Four supplemental password-hash checks: PASS. An isolated 10.0.16 hasher successfully verifies a fictional IdentityV3 hash generated by 10.0.15; accepts a legacy IdentityV2 hash with the existing SuccessRehashNeeded signal; rejects an incorrect password; and hashes/verifies a new password. These checks used scratch projects outside the repository, not real accounts, and are separate from the 233 xUnit cases. The old-version fixture generator intentionally emitted NU1902; it is not part of the patched solution.

The targeted vulnerability was remediated in the resolved solution dependency graph during that maintenance implementation. Its only repository edits were the one-line Identity package reference and this verification record; application source, schema, migrations, tests, UI and hashing configuration were unchanged. The independent regression gate that remained open after the Codex run is now closed by the following actual results.

### Independent post-patch verification — December 10, 2026

The project owner supplied these actual subsequent results from the configured PowerShell session against the patched working tree, based on commit `1c69910ca6734958d14958bce90466ab6b97b575`. They are distinct from Codex's earlier skipped-test run and were not rerun for this documentation-only closure.

| Check / measurement | Independent post-patch result |
| --- | --- |
| Database safety configuration | PASS |
| Dependency restoration | PASS |
| Debug solution compilation | PASS |
| Automated tests | 233 total, 233 passed, 0 failed, 0 skipped |
| PostgreSQL integration tests | 65/65 passed |
| Non-database tests | 168/168 passed |
| Test execution duration | 10.3 seconds |
| Test command completion duration | 10.5 seconds |
| Dependency vulnerability audit | PASS — all four solution projects report no vulnerable packages, including transitive dependencies |
| GHSA-47j5-f64q-w7xc | No longer reported |
| Resolved Microsoft.Extensions.Identity.Core | 10.0.16 |
| Git diff validation | PASS |

**Targeted security maintenance: PASS. Independent post-patch regression gate: CLOSED. B01–B09 functional backend verification and targeted dependency remediation are complete.** Manual desktop acceptance, team integration, review revision policy acknowledgment and B10 published application verification remain pending. This closure changes only this verification document; it does not modify the package reference, source code, database schema, migrations or tests, and does not create a commit, push or merge.

## Schema, handoff and release gate

The historical closure below describes B01–B09 and its security maintenance checkpoint. The subsequent integrated-main data revision has its own verification record at the end of this document.

All fourteen application tables, two existing migrations, foreign keys, numeric columns, cascade relationships and unique constraints remain unchanged. No migration was created, no database was reset, and no credential/permission change occurred. No student-facing/authentication, audio, transcription, AI integration, offline sync, audit-history or release-publication feature was added.

Use [assessment-results-handoff.md](assessment-results-handoff.md) for registrations, exact signatures, DTO examples, bounds, feedback/review policy, errors, refresh behavior, fixture IDs and shared-lock requirements. Keep AI suggestions separate from teacher decisions, derive Reviewed without changing Submitted, and display UTC instants in Asia/Manila.

Independent B01–B09 functional backend verification and targeted dependency remediation are complete: **233/233 passed, including 65/65 PostgreSQL integration tests and 168/168 non-database tests, with zero failures or skips**. The Identity dependency fix, vulnerability audit and targeted maintenance checkpoint are PASS; the independent post-patch regression gate is CLOSED. Remaining gates are manual desktop acceptance, team integration (including frontend calls and bounded file reading), review revision policy acknowledgment and B10 published application verification. AC-01–AC-08 still require separate desktop workflow acceptance. B10 verifies the Windows published artifact, runtime/database configuration, clean-machine launch and release evidence. No publication, commit, push or merge is performed by this documentation update.

## Integrated-main Backend and Data Revision — December 10, 2026

**Implementation complete; independent backend automated verification: PASS.** Desktop acceptance and team integration remain pending. This revision starts from integrated main `f393006d16b49ab3abf6f69a86200fccde6756c0` (PR #3) on the already-existing `feature/teacher-desktop-data` branch. Initial working tree was clean. After fetching origin, HEAD and origin/main were identical (0 commits ahead/behind); backend/security commit `e1c37458e4001e7f6b8fd8d91ed921eff19b1566` was confirmed an ancestor. No branch was overwritten or merge performed.

| Check | Initial integrated-main baseline (Codex) | Earlier revision run (Codex) |
| --- | --- | --- |
| Restore | PASS | PASS |
| Debug build | PASS; 0 warnings, 0 errors | PASS; 0 warnings, 0 errors |
| Total tests | 233 | 259 |
| Passed / failed / skipped | 168 / 0 / 65 | 184 / 0 / 75 |
| PostgreSQL tests executed | 0 | 0 |
| New cases | — | 26: 16 non-database passed, 10 PostgreSQL skipped |
| Dependency vulnerability audit | Secure Identity 10.0.16 retained | PASS; no vulnerable packages in all four projects, including transitive dependencies |
| Diff whitespace check | PASS | PASS |

Both SAYSAI_POSTGRES and SAYSAI_TEST_POSTGRES were unavailable to the earlier Codex process. No credentials were invented, no database was substituted, and no PostgreSQL test was executed. The 65 existing PostgreSQL tests plus 10 new cases were pending after that run; the subsequent independent execution below passed all 75. The earlier independent **233/233** result remains historical evidence for the earlier backend/security baseline; it does not verify these new SQL queries or persistence assertions. All 168 existing non-database cases remain passing alongside the 16 new cases.

### Subsequent independent revision verification — December 10, 2026

The project owner supplied the following actual independent results for `feature/teacher-desktop-data`, starting from integrated main `f393006d16b49ab3abf6f69a86200fccde6756c0`. This execution is distinct from the earlier Codex run above with 75 skipped PostgreSQL cases. Tests were not rerun for this documentation-only closure.

| Check / measurement | Independent revision result |
| --- | --- |
| Database safety configuration | PASS |
| Dependency restoration | PASS |
| Debug solution compilation | PASS |
| Automated tests | 259 total, 259 passed, 0 failed, 0 skipped |
| PostgreSQL integration tests | 75/75 passed |
| Non-database tests | 184/184 passed |
| Previous baseline / added revision cases | 233 / 26 |
| Test execution duration | 17.3 seconds |
| Test command completion duration | 17.7 seconds |
| Dependency vulnerability audit | PASS — all four solution projects report no vulnerable packages, including transitive dependencies |
| Git diff validation | PASS |

The uploaded eighteen-file source archive was independently inspected, including the new contracts, enrollment queries, assessment and roster queries, material retrieval, grade validation and persistence test implementations. No blocking issue was identified in the inspected implementation. This is the supplied independent inspection result, not a new inspection performed during this documentation update.

**Independent backend automated verification: PASS; independent PostgreSQL regression gate: CLOSED.** Shared contract acknowledgment by Hannah and Xerxes, frontend integration, preview adapter compatibility with the new query controls, safe Windows attachment launching, actual desktop restart verification, combined manual acceptance and Windows x64 release verification remain outstanding. No team acknowledgment or manual acceptance is implied by the automated results or archive inspection.

Implemented coverage and boundaries:

- `TeacherDesktopDataRevisionTests`: authentication/DI registrations, identifier/query/enum/page/search validation, cancellation, canonical grade rejection, compatible DTO defaults, eleven fictional names and evidence 4/3/4 distribution.
- `TeacherDesktopDataPostgresTests`: all enrolled students and ownership; literal assessment search and four stable sorts; name/status roster filtering and four sorts before pagination, global vs filtered counts, 10/1 pages and overflow safety; exact material filename/MIME/full bytes; canonical grade creation and unchanged historical reads; Manila PM/noon/midnight create/edit/fresh-service UTC persistence; second teacher decision surviving fresh services with original AI evidence unchanged, including missing AI.
- Existing grade saves, evidence intake, assessment locking/deletion, migrations, records, database mappings, package versions, views and view models remain unchanged. Two existing class-creation test inputs now send canonical `10`; the existing malformed-Unicode fixture test targets the renamed fictional student.
- PostgreSQL provider `ToQueryString()` inspection confirmed translation of owned-class nested projections, parameterized escaped ILIKE, status ranking, ordering and pagination. This inspection did not connect to PostgreSQL and is not relational execution evidence.
- Preview changes are confined to the shared seed's names. Evidence retains 4/3/4; the separate preview distribution remains 8/1/2. Existing global fixture IDs with old names conflict intentionally with renamed identities; coordinate disposable synthetic data rather than reset databases or bypass identity validation.

See [teacher-desktop-data-revision-handoff.md](teacher-desktop-data-revision-handoff.md) for exact provisional additive interfaces, DTOs, registrations, sort tie-breakers, error/cancellation behavior, usage, score/deadline presentation, fixture binding and the prepared PR description. Hannah/Xerxes acknowledgment is outstanding and has not been claimed. Hannah owns UI wiring, resetting Page after query changes, safe temporary attachment handling and default-app launching. Xerxes coordinates integration and the eventual main-target PR. No commit, push, PR creation, merge, desktop restart, attachment launch, screenshot or publication was performed.

### Independent revision verification commands

In the configured PowerShell session, first validate **without printing connection strings** that SAYSAI_POSTGRES targets `saysai_desktop_dev` and SAYSAI_TEST_POSTGRES targets `saysai_desktop_test`. Preserve the existing PostgreSQL fixture safeguards; never substitute the development database for test execution. Then run from the repository root:

```powershell
git status --short
git diff --check
dotnet restore .\SaysAI.Teacher.slnx
dotnet build .\SaysAI.Teacher.slnx --configuration Debug --no-restore
dotnet test .\SaysAI.Teacher.slnx --configuration Debug --no-build --logger "console;verbosity=minimal"
dotnet list .\SaysAI.Teacher.slnx package --vulnerable --include-transitive
```

The subsequent independent execution recorded above passed all 259 cases, including 75 PostgreSQL cases, with zero skips. These commands remain the reproducible verification procedure. Fresh-service persistence checks do not prove desktop process restart. Shared contract acknowledgment by Hannah and Xerxes, frontend integration, preview adapter compatibility with new query controls, safe Windows attachment launching, actual desktop restart verification, combined manual acceptance, review revision policy acknowledgment and Windows x64 release verification remain separate pending gates. No schema, migration, dependency, authentication or release change is introduced by this revision.
