# SaysAI Teacher Desktop

Teachers can create oral assessments, reuse rubrics and review student work.
The teacher can edit criterion scores and save feedback while preserving the
original AI suggestions. This repository contains the teacher application,
built with C#, .NET 10, Avalonia, CommunityToolkit.Mvvm, EF Core and PostgreSQL.

[View the PostgreSQL ERD (PDF)](docs/SaysAI-PostgreSQL-ERD.pdf) · [Synthetic evidence guide](fixtures/evidence/README.md) · [Backend verification](docs/contracts/backend-verification.md)

## Start with fictional data

Install the .NET 10 SDK to run from source. Open PowerShell in the repository
root, beside `SaysAI.Teacher.slnx`. The first restore may need internet access.

```powershell
dotnet restore
dotnet run --project src/SaysAI.Teacher.Desktop -- --preview
```

Open **Grade 10 - Science → Photosynthesis** and choose a submitted student.
Open **Rubric Result** to inspect the criteria, or **Rubrics** to browse the
library. Preview uses fictional records, requires no PostgreSQL server or
account, and discards changes on exit.

In Visual Studio, open `SaysAI.Teacher.slnx`, set `SaysAI.Teacher.Desktop` as
the startup project and select **UI Preview**. Choose **SaysAI Teacher** for
persistent work after configuring PostgreSQL.

## Run with PostgreSQL

1. Start PostgreSQL. Create an empty database named `saysai_teacher` owned by
   a login that can create and update tables. In pgAdmin, use **Databases →
   Create → Database** and choose that login as the owner.
2. Set the connection in a local PowerShell session. Replace the example
   login, password and port. Keep real credentials out of Git and recordings.
3. From the repository root, restore the EF tool and apply the migrations.

```powershell
$env:SAYSAI_POSTGRES = 'Host=localhost;Port=5432;Database=saysai_teacher;Username=your_role;Password=your_password'
dotnet tool restore
dotnet restore
dotnet ef database update --project src/SaysAI.Teacher.Data --startup-project src/SaysAI.Teacher.Data
dotnet run --project src/SaysAI.Teacher.Desktop
```

On first launch, choose **Create account**, register a teacher and sign in.
A new database starts empty. **Add class** creates a section with a subject,
grade level and invite code. Use **Classwork** for assessments and **People**
for the class roster.

**If sign-in is disabled**, check that the application inherited
`SAYSAI_POSTGRES`. Launch it from the same PowerShell session where you set
the variable. For F5, supply the variable to Visual Studio before starting
it. If the connection fails, check the server, port, database, login and
migration status. Reuse the same database and teacher account on restart.

## Try the three workflows

1. **Create a reusable rubric.** Open **Rubrics → New rubric**. Add a title,
   descriptions and positive point limits. Save it and check that the rubric
   appears in the library.
2. **Create an assessment.** Open a class and choose **Classwork → Add
   assessment**. Enter a title, description, question and Manila deadline.
   Attach a reference file and select the saved rubric. Save and reopen the
   assessment to inspect the copied criteria and attachment. Later edits are
   limited to description and deadline. Deadlines are stored in UTC.
3. **Review a submission.** Use Preview or a class with prepared submissions.
   Open a submitted student, read the conversation and AI summary, then edit
   **Score** under **Rubric Result**. For two 10-point criteria, scores of 8
   and 7 give 15/20 (75%). Save feedback and the final teacher decision.
   **Reviewed** appears on the row and the student still counts as submitted.

To check persistence, close and relaunch in PostgreSQL mode. Sign in as the
same teacher and reopen the saved record. A newly created rubric or assessment
also works for this check when there are no submissions.

### Where student evidence comes from

Normal mode reads existing enrollments, sessions and evidence from PostgreSQL.
Migrations create the schema only. The teacher interface omits the JSON import
action proposed in the scope reconciliation. Development and tests use a
validated intake service. The [fixture generator](fixtures/evidence/README.md)
creates synthetic files with its own 10- and 5-point rubric and does not
populate the database by itself. Student submission, live AI generation and
mobile synchronization are outside the desktop application.

## Validate the application

Try saving a blank assessment title or entering 11 for a criterion capped
at 10. Correct the rejected value and save again.

**Option A — transactional deletion.** Use a disposable assessment. Preview
the saved-answer count, cancel and check that the assessment remains. Only
confirm if you intend to permanently remove its dependent records. The
database tests check that deletion preserves enrollments, reusable rubrics
and unrelated assessments. They also force a commit failure to verify rollback.
Deleting an empty assessment alone cannot demonstrate these database checks.

### Build and run xUnit tests

```powershell
dotnet build SaysAI.Teacher.slnx -c Release
dotnet test SaysAI.Teacher.slnx -c Release
```

The test project is in [tests/SaysAI.Teacher.Tests](tests/SaysAI.Teacher.Tests).
PostgreSQL tests are skipped when `SAYSAI_TEST_POSTGRES` is unset. For the full
suite, first create a separate, disposable database named `saysai_test`. The
tests apply migrations and insert synthetic records. Never use the teacher
database for these tests.

```powershell
$env:SAYSAI_TEST_POSTGRES = 'Host=localhost;Port=5432;Database=saysai_test;Username=your_test_role;Password=your_password'
dotnet test SaysAI.Teacher.slnx -c Release
```

## Publish or run the Windows x64 release

To produce a self-contained build from the repository root, run

```powershell
dotnet publish src/SaysAI.Teacher.Desktop -c Release -r win-x64 --self-contained true -o .\artifacts\win-x64
```

If you already have the submitted Windows ZIP, extract the whole archive.
Keep all runtime files and assets together. Open PowerShell in the folder
containing the executable. The published app includes the .NET runtime.
PostgreSQL is separate. For persistent use, prepare the database as above
and set `SAYSAI_POSTGRES` in the launching session.

```powershell
# Choose one launch mode
.\SaysAI.Teacher.Desktop.exe --preview
# Or, with PostgreSQL configured
.\SaysAI.Teacher.Desktop.exe
```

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
- The assessment and result services implement `IAssessments` and `IAssessmentResults`. Resolve the signed-in teacher from `TeacherSession` inside each operation and check class ownership before reading or writing assessment data. Convert timestamps to UTC before saving. `EditAssessment` accepts description and deadline. `AssessmentRosterPage.PageSize` is 10.
- The roster comes from class enrollments. An enrolled student with no session has the `NotAttempted` display status. A stored session has `InProgress` or `Submitted` status. Keep the AI evidence and teacher review in their respective records. The validated JSON intake service is available to development and test code.
- `IAssessmentDeletion` is registered and ready for the assessment UI. Call `PreviewAsync` to get the count of students with saved answers. Pass the complete returned preview to `ConfirmAsync` only after the teacher confirms. A returned preview means the impact changed and the UI must ask again. A `null` result means the deletion committed, and the UI can refresh the assessment and roster views. Canceling requires only dismissing the confirmation.
- For assessment edits, result intake, and review writes, begin a PostgreSQL transaction and call `context.LockOwnedAssessmentAsync(assessmentId, teacherId, cancellationToken)` before reading or changing assessment-owned records. Keep the transaction open through the write and commit. Deletion uses the same lock to protect the interval between its final impact check and commit. If a review operation starts with a session ID, resolve its assessment ID, acquire the lock, and then re-read the session before writing.
