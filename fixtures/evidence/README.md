# Synthetic evidence fixtures

`EvidenceFixtureFactory.cs` is the reproducible **template** and variant builder. It contains only fictional names/external identities and no production UUIDs. The small console project is fixture tooling, outside the application solution and DI. Tests link the same builder source to prevent divergent fixtures. No table writes or teacher-creation shortcuts occur.

First create the class and assessment through the teacher workflow (B03/B04), with Understanding max 10 and Clarity max 5, and obtain their persisted IDs. Bind to assessment-owned criteria, never reusable-rubric IDs. Then from repository root:

```powershell
dotnet run --project fixtures/evidence/SaysAI.EvidenceFixtures.csproj -- <class-uuid> <assessment-uuid> <understanding-criterion-uuid> <clarity-criterion-uuid> <output-directory>
```

Use a scratch output directory; the command writes/overwrites seventeen named JSON files there. Binding rejects empty/duplicate UUIDs but cannot verify they exist: this must be checked by B05. Only properly bound valid fixtures become import candidates; parser success is not authorization or proof of database validity. No generated files need to be committed. Stable IDs `fictional-student-01` through `11` and sessions `fictional-session-05` through `11` intentionally repeat across runs for the same test scenario. Use an isolated assessment/test environment and do not repurpose them as real student identities.

| Files generated | Intended use |
| --- | --- |
| valid-eleven, identical-repeat | Exact same bytes; semantic repeat/no-op integration scenario |
| forward-in-progress | Append answer to partial session 05, preserving existing evidence |
| in-progress-to-submitted | Session 06 advances with a valid submission time and AI fields |
| conflicting-submitted | Changes a frozen submitted answer; **structurally valid**, B05 must reject after baseline import |
| duplicate-student, duplicate-session, duplicate-criterion | Structural duplicate rejection |
| invalid-status, invalid-timestamps | Structural enum/time rejection |
| negative-score, excessive-precision | Structural score rejection |
| mismatched-assessment, mismatched-criterion | Nonempty foreign UUIDs; **structurally valid**, B05 must reject mismatched database references |
| teacher-review-injection, unsupported-version, malformed | Strict JSON/version rejection |

For future stateful B05 tests, begin each scenario from an independent valid-eleven baseline. Variants are alternatives, not a sequential batch. The baseline includes four unattempted, three in progress and four submitted students; one partial session has no AI score/summary. Submitted totals differ. B06 must demonstrate 10 rows then 1 row with global 4/3/4 counts. Structural tests do not verify persistence, no-op detection, conflict handling, or ownership.
