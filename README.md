# SaysAI Teacher Desktop

C# and .NET 10 with Avalonia, CommunityToolkit.Mvvm, EF Core, and PostgreSQL. Open `SaysAI.Teacher.slnx` in a .NET 10-compatible IDE.

## Run the desktop

Install the .NET 10 SDK and have PostgreSQL running. Create an empty development database for SaysAI and a PostgreSQL login that can create and update tables in it. Set the connection string in the terminal or in your IDE's run environment.

```powershell
$env:SAYSAI_POSTGRES = 'Host=localhost;Port=5432;Database=saysai_teacher;Username=your_dev_login;Password=your_dev_password'
dotnet tool restore
dotnet restore
dotnet ef database update --project src/SaysAI.Teacher.Data --startup-project src/SaysAI.Teacher.Data
dotnet run --project src/SaysAI.Teacher.Desktop
```

Use the real credentials only in your local environment. The app starts at teacher sign-in. See the [frontend handoff](docs/teacher-frontend-handoff.md) for connected screens, the development fixture, and verification steps.

Normal mode saves assessments and teacher decisions in PostgreSQL. For a submitted assessment, use **Rubric Result** to edit criterion scores and review the calculated percentage. The published screen displays evidence already available for the assessment. The [synthetic fixture guide](fixtures/evidence/README.md) and [backend handoff](docs/contracts/assessment-results-handoff.md) describe evidence intake for development and verification. Preview mode uses fictional session data.

### Run with F5 in Visual Studio

Set `SaysAI.Teacher.Desktop` as the startup project. To make the database setting available to F5, add `SAYSAI_POSTGRES` as a Windows **user** environment variable and restart Visual Studio. A variable set with `$env:SAYSAI_POSTGRES` in a separate PowerShell session is available only to that session and the processes it starts. Run the migrations from a terminal that has the same setting.

### Preview screens without signing in

Select the **UI Preview** launch profile next to the Run button in Visual Studio and press F5, or run this from the repository folder.

```powershell
dotnet run --project src/SaysAI.Teacher.Desktop -- --preview
```

The app opens directly to a fictional dashboard. Open **Grade 10 - Science** and **Photosynthesis** to see the roster and student results. **Rubrics** opens a seeded library. To view the sign-in and registration forms, choose **Preview sign-in screen**, then **Create account**. Use **Open preview dashboard** to return. Preview mode uses in-memory data and needs no database connection.

## Team handoff

| Project | Responsibility |
| --- | --- |
| `SaysAI.Teacher.Desktop` | Avalonia views and ViewModels. `App.Services` exposes the composition root. |
| `SaysAI.Teacher.Application` | Service contracts, request and result types, and signed-in teacher context. |
| `SaysAI.Teacher.Data` | PostgreSQL mappings and migrations, account, class and rubric services, and service registration. |
| `SaysAI.Teacher.Tests` | Input validation and PostgreSQL integration checks. |

- The frontend can wire `ITeacherAccounts` and `IClassSections` now. Registration creates the profile. Sign-in returns the teacher and establishes the in-memory `TeacherSession`. An unsuccessful sign-in returns `null`. Validation errors expose a message and, when applicable, a field name through `TeacherRequestException`.
- For registration, middle name is optional. Teacher IDs are text and retain leading zeros. Passwords must be 12 to 128 characters. The class service generates a GUID and a unique, copyable invite code.
- The Rubric Library uses `IReusableRubrics.CreateAsync` to save a title and ordered criteria, `ListAsync` to populate the picker, and `GetAsync` to open or preview a rubric. Each operation uses the signed-in teacher. A criterion requires a name, description, and positive points with up to two decimal places.
- On assessment creation, preview library criteria through `IReusableRubrics.GetAsync`. In normal mode, the desktop sends the selected `ReusableRubricId` and the service copies the ordered criteria to the assessment. Rubric templates stay available when an assessment is deleted.
- Assessment backend work starts with `IAssessments` and `IAssessmentResults`. Resolve the signed-in teacher from `TeacherSession` inside each operation and check class ownership before reading or writing assessment data. Convert timestamps to UTC before saving. `EditAssessment` accepts description and deadline. `AssessmentRosterPage.PageSize` is 10.
- The roster comes from class enrollments. An enrolled student with no session has the `NotAttempted` display status. A stored session has `InProgress` or `Submitted` status. Keep the AI evidence and teacher review in their respective records. The scope sheet proposes a validated JSON file as the input for the desktop demo.
- `IAssessmentDeletion` is registered and ready for the assessment UI. Call `PreviewAsync` to get the count of students with saved answers. Pass the complete returned preview to `ConfirmAsync` only after the teacher confirms. A returned preview means the impact changed and the UI must ask again. A `null` result means the deletion committed, and the UI can refresh the assessment and roster views. Canceling requires only dismissing the confirmation.
- For assessment edits, result intake, and review writes, begin a PostgreSQL transaction and call `context.LockOwnedAssessmentAsync(assessmentId, teacherId, cancellationToken)` before reading or changing assessment-owned records. Keep the transaction open through the write and commit. Deletion uses the same lock to protect the interval between its final impact check and commit. If a review operation starts with a session ID, resolve its assessment ID, acquire the lock, and then re-read the session before writing.

## Tests

```powershell
dotnet test
```

To run the database checks too, set `SAYSAI_TEST_POSTGRES` to a separate, disposable PostgreSQL database before running the command. The tests apply the migrations and insert synthetic records for sign-in, ownership, reusable rubric persistence, referential integrity, changed-impact confirmation, cascade deletion, and rollback after a failed commit.
