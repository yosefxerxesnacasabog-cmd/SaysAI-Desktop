# SaysAI teacher frontend handoff

## Run and review

Follow the [README setup](../README.md), apply the migrations, and set `SAYSAI_POSTGRES` for live workflows. Use a fresh database to rehearse the [fictional Filipino evidence fixture](../fixtures/evidence/README.md). To inspect the same screens without signing in or connecting to PostgreSQL, select **UI Preview** in Visual Studio or run the preview command below.

```powershell
dotnet run --project src/SaysAI.Teacher.Desktop -- --preview
```

## Completed screens and service bindings

| Screen | Behavior and services |
| --- | --- |
| Home and class creation | Home displays the signed-in teacher's class cards using `IClassSections`. The card grid reflows from three columns, and the Add class form offers Grades 7–10. Opening a class reveals Students in the sidebar. |
| Class assessments and Students | The full class assessment list uses `IAssessments.ListAsync`, with title search and title/deadline sorting. Students gathers enrollments from the class's owned assessment roster through `IAssessmentResults.GetRosterAsync` when an assessment exists. A class without assessments still needs a standalone enrollment query. |
| Assessment editor and details | `IAssessments` saves and edits; `IAssessmentDetails.GetAsync` reopens ordered questions, material metadata, and rubric criteria. Date entry uses the month name and AM/PM. Display dates use Manila time, and saves preserve the UTC instant. File links save preview attachments. Live file retrieval needs an owned content query. `IAssessmentDeletion` still handles preview, cancel, and confirmation. |
| Rubrics | Custom totals update as criteria change. Selecting a saved rubric calls `IReusableRubrics.GetAsync` automatically, and the live save sends its ID for the backend to copy the rubric. |
| Roster, import, and results | `IAssessmentEvidenceImport.ImportAsync` imports JSON. `IAssessmentResults.GetRosterAsync` supplies all source pages before the desktop applies search, sorting, and status filters. `GetAsync` and `SaveDecisionAsync` load and save the raw teacher score and feedback. The score prefills from a saved decision or the original AI suggestion. The percentage updates against the full saved rubric total. |

## Verification

Run from the repository root. Set `SAYSAI_TEST_POSTGRES` to a disposable database before the test command to include the PostgreSQL cases.

```powershell
dotnet restore
dotnet build -c Release --no-restore -m:1 /p:UseSharedCompilation=false
dotnet test -c Release --no-build --no-restore
```

- Release build passed with zero warnings and errors. All 233 tests passed with PostgreSQL enabled.
- A native preview walkthrough verified the class grid at 1280 and 850 pixels, grade selection, contextual Students navigation, title search, custom and saved rubric totals, 10/1 roster paging, filtering back to page one, and valid and invalid score percentages. It rendered the AI and student conversation on opposite sides.
- In normal mode, a Windows smoke harness used the production services and a fresh PostgreSQL database to create an assessment, import the revised 11-student JSON, and save a teacher score of 9 out of 15 with feedback. It reopened the result for editing, then launched a new process and verified that the teacher score, feedback, original AI suggestion of 7, and the January 15, 2027 3:30 PM Manila deadline reopened intact. The harness supplied JSON to the same import command in place of the Windows file dialog.

## Backend coordination

- PR #5 added the teacher-owned `IClassEnrollments` and `IAssessmentMaterials` capabilities to main. The next frontend integration can bind those contracts after team acknowledgment. Students currently uses the assessment roster when an assessment exists, and reference file saving is available in preview.
- PR #5 also provides server-side assessment and roster filters and sorting through `IAssessmentListQueries` and `IAssessmentRosterQueries`. The existing desktop controls still apply their filters locally.
- The full release check and merge remain with Xerxes.
