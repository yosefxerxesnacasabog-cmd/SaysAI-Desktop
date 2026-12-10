# Synthetic evidence fixtures

The eleven synthetic Filipino-style names are Althea Abad, Gabriel Aquino, Sofia Bautista, Miguel Cruz, Isabella Dela Cruz, Rafael Garcia, Andrea Lopez, Daniel Mendoza, Patricia Reyes, Joshua Santos and Maria Villanueva. They are fictional demo identities, not real students. Their identifiers and 4 NotAttempted / 3 InProgress / 4 Submitted distribution are unchanged.

`EvidenceFixtureFactory.cs` is the reproducible **template** and variant builder. It contains only fictional names/external identities and no production UUIDs. The small console project is fixture tooling, outside the application solution and DI. Tests link the same builder source to prevent divergent fixtures. No table writes or teacher-creation shortcuts occur.

First create the class and assessment through the teacher workflow (B03/B04), with Understanding max 10 and Clarity max 5, and obtain their persisted IDs. Bind to assessment-owned criteria, never reusable-rubric IDs. Then from repository root:

```powershell
dotnet run --project fixtures/evidence/SaysAI.EvidenceFixtures.csproj -- <class-uuid> <assessment-uuid> <understanding-criterion-uuid> <clarity-criterion-uuid> <output-directory>
```

Obtain those arguments from `IAssessmentDetails.GetAsync` after creating a real assessment through the teacher workflow: `details.Assessment.ClassSectionId`, `details.Assessment.Id`, and the IDs of the assessment-owned Understanding and Clarity criteria. Use maxima 10 and 5 for this fixture. For example, pass these actual retrieved values as PowerShell variables, not invented UUID literals:

```powershell
dotnet run --project fixtures/evidence/SaysAI.EvidenceFixtures.csproj -- $classId $assessmentId $understandingCriterionId $clarityCriterionId .\artifacts\fictional-evidence
```

`valid-eleven.json` is the import candidate for that fresh assessment; the other 16 files are independent scenario variants. Stable external student IDs with **old demo names already imported into a database will intentionally conflict** with this renamed dataset. A new assessment alone does not remove a global student-name conflict. Use fresh disposable fictional test data as coordinated by the team leader. Do not reset databases, rename existing students, weaken identity validation or apply a migration to accommodate the demo rename.

Use a scratch output directory; the command writes/overwrites seventeen named JSON files there. Binding rejects empty/duplicate UUIDs but cannot verify they exist: B05 checks them. Only properly bound valid fixtures become import candidates; parser success is not authorization or proof of database validity. No generated files need to be committed. Student identities `fictional-student-01` through `11` remain globally stable. Sessions now use `fictional-session-<assessment UUID in N format>-05` through `11`: the same assessment reproduces the same IDs, while different assessments cannot collide. This corrects the B02 global-session collision without changing the fictional roster. Use isolated test environments and do not repurpose these identities as real students.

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
