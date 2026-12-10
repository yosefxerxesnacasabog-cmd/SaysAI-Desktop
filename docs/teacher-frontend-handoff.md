# SaysAI teacher frontend handoff

## Run the desktop

Follow the [README setup](../README.md) with .NET 10 and a PostgreSQL development database. Apply both migrations and set `SAYSAI_POSTGRES` in the process that launches the app.

```powershell
dotnet run --project src/SaysAI.Teacher.Desktop
```

Use the fixture for screen review while the assessment and results implementations are pending.

```powershell
dotnet run --project src/SaysAI.Teacher.Desktop -- --frontend-demo
```

The development banner identifies the fixture. Accounts, classes, and reusable rubrics still use PostgreSQL. The fixture stores assessments and teacher decisions in memory and resets on process exit. It generates 11 fictional students for every assessment. Use a disposable database for rehearsal.

The desktop uses the supplied SaysAI logo and the prototype's cream sidebar, mint panels, green navigation, and gold evidence accents. The dashboard counts class sections and assessments from the connected services. Assessment setup groups details, rubric criteria, and questions into separate panels and marks invalid inputs in place. Attempted results have Details, Rubric Result, and Conversation tabs. The AI summary and final decision stack below the tabs on narrower windows.

## Screens and service bindings

| Screen or action | Binding and status |
| --- | --- |
| Registration, sign-in, sign-out | Live `ITeacherAccounts`. The registration form shows service validation alongside the relevant field. |
| Class home and creation | Live `IClassSections`. Cards show the class ID and invite code. The copy action uses the Windows clipboard. |
| Rubric Library, New Rubric, saved rubric details | Live `IReusableRubrics.ListAsync`, `CreateAsync`, and `GetAsync`. Criteria are saved and displayed in entry order. |
| Class assessment list, Add Assessment, and description/deadline edit | Calls `IAssessments.ListAsync`, `CreateAsync`, and `EditAsync` when registered. The form uses the live rubric library for the picker and sends the previewed criteria through `CreateAssessment.Criteria`. Deadlines are entered in Manila time and sent in UTC. Listing, creation, and edits use the fixture in development mode. |
| Saved assessment details | The title, questions, material names, and criteria are read-only. The fixture and assessments created during the current session can supply this content. Assessments reopened from the database need a detail query. |
| Assessment deletion | Production composition uses live `IAssessmentDeletion.PreviewAsync` and `ConfirmAsync`. The UI passes the complete preview, shows any renewed warning, and refreshes after commit. Opening a live assessment from the UI depends on the assessment listing implementation. Development mode uses the fixture for deletion. |
| Participation, paged roster, student evidence, and teacher decision | Calls `IAssessmentResults.GetRosterAsync`, `GetAsync`, and `SaveDecisionAsync` when registered. The fixture supplies these operations in development mode. |
| JSON import | The control shows that intake is pending. Stephen's contract is required before the file picker and import action can be connected. |

## Verification and walkthrough

The solution built with zero warnings and errors. All 12 existing tests passed with a separate disposable PostgreSQL database, including changed deletion impact, authorization, cascades, and rollback. A frontend command smoke harness passed 25 assertions against PostgreSQL and the development fixture. The native Avalonia sign-in window rendered on Windows. The table records what the harness verified and how to reproduce the scenarios in the app.

| Scenario | Walkthrough and expected outcome | Verified |
| --- | --- | --- |
| Registration and class home | Use a fictional Gmail address and a teacher number with leading zeros. Submit once with mismatched passwords and correct the confirmation. Sign in, create a class, copy its invite code, and reopen the class from the home screen. | PostgreSQL through view-model commands. The copy command was checked with a test clipboard. |
| Reopen a reusable rubric | Save two criteria with 10 and 5 maximum points. Try a zero before saving and verify the draft survives. Sign out, sign in again, and reopen the saved rubric with both criteria in the original order. | PostgreSQL through a fresh workspace and view-model commands. |
| Apply a saved rubric | In Add Assessment select the library rubric, choose **Preview and use rubric**, and check the 15-point total across both criteria. Enter questions, attach a file, and save in development mode. | PostgreSQL for rubric selection. Fixture for assessment save. |
| Edit an assessment | Reopen the assessment, choose **Edit description and deadline**, and change both fields. The title, questions, materials, and rubric remain read-only in the details. | Fixture through view-model commands. |
| Page the roster | Open the assessment. The participation cards show 8 Not Attempted, 1 In Progress, and 2 Submitted. Choose **Next** to move from ten rows to one row while counts stay fixed. | Fixture through view-model commands. |
| Review student results | Open Sample Student 01 for Details only, Student 02 for an in-progress transcript, and Student 03 for submitted evidence and the final decision form. A score above the rubric total is rejected. Save 12 points and feedback, then reopen the result. The saved decision is displayed separately from the 15-point AI suggestion. | Fixture through view-model commands. |
| Cancel and confirm deletion | Preview deletion and check the warning for three students with saved answers. Cancel and reopen the warning. Confirm, then verify the assessment disappears and the library rubric remains. A service response with updated impact prompts for confirmation again. | Fixture and a changed-preview test double through view-model commands. PostgreSQL integration tests verified cascades and rollback. |

## Integration for Stephen and Xerxes

- Register the PostgreSQL `IAssessments` and `IAssessmentResults` implementations in the existing service collection. The desktop resolves both from that collection in normal mode.
- Agree on an owned assessment detail query returning persisted questions, saved material metadata, and the assessment's rubric criteria. The current `AssessmentSummary` contains only ID, class ID, title, description, and deadline. Connect the detail query when opening a saved assessment, including after restart.
- Share the JSON intake interface and a validated 11-student JSON fixture. The import screen needs the current assessment ID, a success or error result, and a roster refresh after a successful commit.
- Confirm supported learning-material types and size limits with Stephen. The desktop applies provisional limits of 10 MiB per file and 25 MiB total per assessment, including previously attached files. It checks reported sizes before opening a selection and bounds reading when the size is unavailable or changes. The frontend passes the accepted file name, media type, and bytes through `LearningMaterialInput`.
- After backend integration, repeat the assessment, intake, grading, restart, and deletion walkthroughs against PostgreSQL in the Windows release build.
