# Teacher desktop revision integration

The integration branch starts from the merged PR #3 baseline at `f393006`. Hannah owns the desktop screens. Stephen owns the PostgreSQL reads, validation, and demo fixtures. Xerxes owns the service handoff, integration, and release verification.

## Service handoff

The following inputs and results describe the proposed behavior. Agree on the exact C# signatures in the backend PR before the desktop binds to them.

| Action | Inputs | Result and behavior |
|---|---|---|
| List enrolled students | Selected class ID | Student IDs and display names for enrollments in that teacher's class, in stable name order. An owned empty class returns an empty list. The result includes students who have never attempted an assessment. |
| List posted assessments | Selected class ID, optional title search, title or deadline sort, direction | Matching assessment summaries for the selected class. Blank search shows all assessments. Default to deadline ascending with a stable ID tie-breaker. |
| Read an assessment roster | Assessment ID, page, optional student-name search, optional attempt status, name or status sort, direction | Apply filters and sort before taking a page. Keep the existing 10 rows per page and use a stable student ID tie-breaker. `TotalStudents` counts the filtered result for pagination. `Counts` represents all attempt statuses for the assessment, so the summary cards stay meaningful during a search. Reset to page 1 when the search or status filter changes. |
| Open stored reference material | Assessment ID and material ID | Return the stored filename, content type, and bytes for the requested assessment material. Authorize the teacher against the owning class and verify the material belongs to that assessment. The desktop gives the file to the Windows default app. Missing or inaccessible records produce an understandable error. |

Searches match trimmed input case-insensitively. Keep the existing blank-search behavior for callers that do not supply query options. Use the signed-in teacher from the session for authorization on every read.

## Shared behavior

- New classes use Grades 7–10. Existing stored grade labels remain readable.
- Show deadlines with an explicit month name and a 12-hour clock in Manila time. Check that 3:30 PM reopens as 3:30 PM on the same date. Use the existing deadline storage.
- In the result editor, load the saved teacher score if present, then the original AI suggestion as the initial value when available. A teacher edits and saves the review score. Show the stored AI suggestion separately. Use the current assessment rubric total to calculate the visible percentage. Keep the percentage unavailable when a value is missing or invalid or the total is zero.
- Use Filipino names for fictional demo students. Generate the revised evidence fixture for a fresh assessment and preserve existing student identities.

## Integration and release checks

1. Compare each teammate branch with current `main`. Verify the frontend uses the agreed class, roster, and attachment services and still works with the available demo fixtures.
2. Run the existing automated suite against a disposable PostgreSQL database. Record the revision commit and actual pass, fail, and skip counts.
3. In the combined Windows app, create a Grade 7–10 class. Check the class cards and contextual Students link. Confirm that the selected class shows every posted assessment.
4. Save and reopen a 3:30 PM deadline. Expand assessment details and verify question numbering and rubric preview. Open a stored attachment and verify the app also gives a clear error for an unavailable file.
5. Add, edit, and remove rubric criteria and observe the live total. Select a saved rubric, then confirm that the correct criteria appear automatically and are used when saving the assessment.
6. Import a fictional roster with more than one page. Verify filtering finds a student outside the first page, sorting is stable, and the status totals still describe the full assessment.
7. Open a submitted result. Check the transcript alignment and percentage calculation. Save the teacher score, edit it again, restart, and verify the saved score, feedback, and original AI suggestion.
8. Cancel a deletion and verify the assessment remains. Confirm deletion of a disposable assessment and verify only its associated records are removed. Publish and launch the self-contained Windows x64 build after the combined checks pass.
