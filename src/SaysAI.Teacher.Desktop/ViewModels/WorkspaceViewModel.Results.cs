using System;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Desktop.ViewModels;

public partial class WorkspaceViewModel
{
    private readonly IAssessmentResults? results;
    private readonly IAssessmentEvidenceImport? evidenceImport;
    private readonly Func<Task<string?>>? pickEvidence;

    public bool CanImportEvidence => evidenceImport is not null && pickEvidence is not null;

    [RelayCommand]
    private Task ImportEvidenceAsync() => RunAsync(async () =>
    {
        if (ActiveAssessment is not { } assessment || evidenceImport is null || pickEvidence is null) return;
        var json = await pickEvidence();
        if (json is null) return;

        var parsed = EvidencePackageParser.Parse(json);
        if (parsed.Package is not { } package || !parsed.IsValid)
        {
            ShowEvidenceErrors(parsed.Errors);
            return;
        }

        var outcome = await evidenceImport.ImportAsync(assessment.Id, package);
        if (outcome.Status == EvidenceImportStatus.Rejected)
        {
            ShowEvidenceErrors(outcome.Errors);
            return;
        }

        Notice = outcome.Status == EvidenceImportStatus.Unchanged
            ? "Evidence is already up to date."
            : $"Evidence imported. Sessions added: {outcome.CreatedSessions}. Updated: {outcome.UpdatedSessions}.";
        await ReadRosterAsync(1);
    });

    private void ShowEvidenceErrors(System.Collections.Generic.IReadOnlyList<EvidenceValidationError> errors)
    {
        var lines = errors.Take(5).Select(error => $"{error.Path} — {error.Message}");
        Error = string.Join(Environment.NewLine, lines);
        if (errors.Count > 5)
            Error += $"{Environment.NewLine}{errors.Count - 5} more errors.";
    }

    [ObservableProperty] private AssessmentRosterPage? roster;
    [ObservableProperty] private StudentAssessmentResult? result;
    [ObservableProperty] private string finalPoints = "";
    [ObservableProperty] private string feedback = "";
    [ObservableProperty] private int resultTabIndex;

    public bool HasResults => results is not null;
    public bool HasPreviousPage => Roster?.Page > 1;
    public bool HasNextPage => Roster is { } page && page.Page < PageCount;
    public int PageCount => Roster is { } page
        ? Math.Max(1, (int)Math.Ceiling((double)page.TotalStudents / AssessmentRosterPage.PageSize))
        : 1;
    public string? PageLabel => Roster is { } page ? $"Page {page.Page} of {PageCount} · {page.TotalStudents} students" : null;
    public bool HasAttempt => Result?.SessionId is not null && Result.Student.Status != AttemptStatus.NotAttempted;
    public bool CanReview => HasAttempt && Result?.Student.Status == AttemptStatus.Submitted;
    public string? ResultStatus => Result is { } item ? StatusLabel(item.Student.Status) : null;
    public string ResultInitials => Result is { } item ? Initials(item.Student.StudentName) : "";
    public bool CanUseSuggestedPoints => CanReview && Result?.AiSuggestedPoints is not null;
    public string? AiScoreLabel
    {
        get
        {
            if (AiPointsWithTotal is { } score)
                return (score.Points / score.Total).ToString("0.##%", CultureInfo.CurrentCulture);
            return Result?.AiSuggestedPoints is { } points ? $"{points:0.##} pts" : null;
        }
    }
    public string? AiPointsBreakdown => AiPointsWithTotal is { } score ? $"{score.Points:0.##} / {score.Total:0.##} pts" : null;
    private (decimal Points, decimal Total)? AiPointsWithTotal =>
        Result?.AiSuggestedPoints is { } points && AssessmentContent?.Criteria.Sum(criterion => criterion.MaxPoints) is > 0 and var total &&
        points >= 0 && points <= total ? (points, total) : null;
    public string? AttemptDuration => Result is { StartedAt: { } start, SubmittedAt: { } end } && end >= start
        ? (end - start).ToString(@"hh\:mm\:ss") : null;
    public string? StartedDisplay => Result?.StartedAt is { } started ? FormatManila(started) : null;
    public string? SubmittedDisplay => Result?.SubmittedAt is { } submitted ? FormatManila(submitted) : null;
    public string? ReviewedDisplay => Result?.Decision is { } decision ? FormatManila(decision.ReviewedAt) : null;

    public static string StatusLabel(AttemptStatus status) => status switch
    {
        AttemptStatus.NotAttempted => "Not Attempted",
        AttemptStatus.InProgress => "In Progress",
        AttemptStatus.Submitted => "Submitted",
        _ => status.ToString()
    };

    partial void OnRosterChanged(AssessmentRosterPage? value)
    {
        OnPropertyChanged(nameof(HasPreviousPage));
        OnPropertyChanged(nameof(HasNextPage));
        OnPropertyChanged(nameof(PageLabel));
    }

    partial void OnResultChanged(StudentAssessmentResult? value)
    {
        OnPropertyChanged(nameof(HasAttempt));
        OnPropertyChanged(nameof(CanReview));
        OnPropertyChanged(nameof(ResultStatus));
        OnPropertyChanged(nameof(ResultInitials));
        OnPropertyChanged(nameof(CanUseSuggestedPoints));
        OnPropertyChanged(nameof(AiScoreLabel));
        OnPropertyChanged(nameof(AiPointsBreakdown));
        OnPropertyChanged(nameof(AttemptDuration));
        OnPropertyChanged(nameof(StartedDisplay));
        OnPropertyChanged(nameof(SubmittedDisplay));
        OnPropertyChanged(nameof(ReviewedDisplay));
    }

    [RelayCommand]
    private Task LoadRosterAsync() => RunAsync(() => ReadRosterAsync(Roster?.Page ?? 1));

    [RelayCommand]
    private Task PreviousPageAsync() => RunAsync(() =>
        HasPreviousPage ? ReadRosterAsync(Roster!.Page - 1) : Task.CompletedTask);

    [RelayCommand]
    private Task NextPageAsync() => RunAsync(() =>
        HasNextPage ? ReadRosterAsync(Roster!.Page + 1) : Task.CompletedTask);

    private async Task ReadRosterAsync(int page)
    {
        if (results is not null && ActiveAssessment is { } item)
            Roster = await results.GetRosterAsync(item.Id, page);
    }

    [RelayCommand]
    private Task OpenResultAsync(StudentAssessmentRow? row) => RunAsync(async () =>
    {
        if (results is null || ActiveAssessment is not { } item || row is null) return;
        Result = await results.GetAsync(item.Id, row.StudentId);
        ResultTabIndex = 0;
        FinalPoints = Result.Decision?.FinalPoints.ToString(CultureInfo.CurrentCulture) ?? "";
        Feedback = Result.Decision?.Feedback ?? "";
        Navigate(Screen.Result, "Assessment Result", item.Title);
    });

    [RelayCommand]
    private Task BackToAssessmentAsync() => RunAsync(async () =>
    {
        if (ActiveAssessment is not { } item) return;
        Result = null;
        FinalPoints = Feedback = "";
        Navigate(Screen.Assessment, item.Title, ActiveClass?.SectionName);
        await ReadRosterAsync(Roster?.Page ?? 1);
    });

    [RelayCommand]
    private void UseSuggestedPoints()
    {
        if (CanUseSuggestedPoints && Result?.AiSuggestedPoints is { } points)
            FinalPoints = points.ToString("G29", CultureInfo.CurrentCulture);
    }

    [RelayCommand]
    private Task SaveDecisionAsync() => RunAsync(async () =>
    {
        if (results is null || !CanReview || Result is not { SessionId: { } id } result) return;
        if (!decimal.TryParse(FinalPoints, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal points) || points < 0)
            throw new TeacherRequestException("Enter nonnegative final points.");
        if (AssessmentContent is { } content && points > content.Criteria.Sum(criterion => criterion.MaxPoints))
            throw new TeacherRequestException("Final points cannot exceed the assessment rubric total.");

        string? comments = Feedback.Length == 0 ? null : Feedback;
        var saved = await results.SaveDecisionAsync(id, new SaveTeacherDecision(points, comments));
        Result = result with { Decision = saved, Student = result.Student with { Reviewed = true } };
        FinalPoints = saved.FinalPoints.ToString(CultureInfo.CurrentCulture);
        Feedback = saved.Feedback ?? "";
        Notice = "Teacher decision saved.";
    });
}
