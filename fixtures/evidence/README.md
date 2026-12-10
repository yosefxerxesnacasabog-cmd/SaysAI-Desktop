# Synthetic evidence fixtures

`EvidenceFixtureFactory.cs` is the reproducible **template** and variant builder. It contains only fictional names/external identities and no production UUIDs. The small console project is fixture tooling, outside the application solution and DI. Tests link the same builder source to prevent divergent fixtures. No table writes or teacher-creation shortcuts occur.

First create the class and assessment through the teacher workflow (B03/B04), with Understanding max 10 and Clarity max 5, and obtain their persisted IDs. Bind to assessment-owned criteria, never reusable-rubric IDs. Then from repository root:

```powershell
dotnet run --project fixtures/evidence/SaysAI.EvidenceFixtures.csproj -- <class-uuid> <assessment-uuid> <understanding-criterion-uuid> <clarity-criterion-uuid> <output-directory>
```

Use a scratch output directory and a fresh test database for the revised Filipino roster. The command writes or replaces seventeen named JSON files in the output directory. Binding rejects empty or duplicate UUIDs. The import service verifies the bound IDs against PostgreSQL. Student identities `fictional-student-ph-01` through `fictional-student-ph-11` use their own prefix so prior fixture identities retain their names. Session IDs include the assessment UUID. Generated JSON stays out of Git.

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

For stateful B05 tests, begin each scenario from an independent valid-eleven baseline. Variants are alternatives, not a sequential batch. The baseline includes four unattempted, three in progress and four submitted students; one partial session has no AI score/summary. Submitted totals differ and equal the supplied rubric-score sum. B06 exposes 10 rows then 1 row with global 4/3/4 counts. Structural tests do not verify persistence, no-op detection, conflict handling, or ownership; EvidencePostgresTests supplies the relational scenarios. Existing global student IDs/names are preserved on import. Integration tests use unique fictional student prefixes to isolate scenarios in the shared disposable test database.
