using System;
using System.Collections.Generic;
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
        await ReadRosterAsync(1, refresh: true);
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
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ScorePercentage)), NotifyPropertyChangedFor(nameof(RubricScoreTotal))]
    private IReadOnlyList<RubricScoreRow> rubricScoreRows = [];
    [ObservableProperty] private string feedback = "";
    [ObservableProperty] private int resultTabIndex;
    [ObservableProperty] private string rosterSearch = "";
    [ObservableProperty] private int rosterStatusIndex;
    [ObservableProperty] private int rosterSortIndex;
    private IReadOnlyList<StudentAssessmentRow>? allRosterStudents;
    private AttemptCounts? allRosterCounts;
    private readonly IAssessmentRosterQueries? rosterQueries;
    private int rosterQueryVersion;

    public IReadOnlyList<string> RosterStatusOptions { get; } = ["All statuses", "Not Attempted", "In Progress", "Submitted"];
    public IReadOnlyList<string> RosterSortOptions { get; } = ["Name A–Z", "Name Z–A", "Status"];

    public bool HasResults => results is not null;
    public bool HasPreviousPage => Roster?.Page > 1;
    public bool HasNextPage => Roster is { } page && page.Page < PageCount;
    public int PageCount => Roster is { } page
        ? Math.Max(1, (int)Math.Ceiling((double)page.FilteredTotalStudents / AssessmentRosterPage.PageSize))
        : 1;
    public string? PageLabel => Roster is { } page ? $"Page {page.Page} of {PageCount} · {page.FilteredTotalStudents} students" : null;
    public bool HasAttempt => Result?.SessionId is not null && Result.Student.Status != AttemptStatus.NotAttempted;
    public bool CanReview => HasAttempt && Result?.Student.Status == AttemptStatus.Submitted;
    public bool HasTotalOnlyDecision => Result?.Decision is { CriterionScores: null };
    public string? ResultStatus => Result is { } item ? StatusLabel(item.Student.Status) : null;
    public string ResultInitials => Result is { } item ? Initials(item.Student.StudentName) : "";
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
    private decimal? EnteredRubricTotal => RubricScoreRows.Count > 0 && RubricScoreRows.All(row => row.ValidScore.HasValue)
        ? RubricScoreRows.Sum(row => row.ValidScore.GetValueOrDefault())
        : null;
    public string RubricScoreTotal => EnteredRubricTotal is { } total
        ? $"{total:0.##} / {SavedRubricTotal:0.##} points"
        : "Enter a score for each criterion.";
    public string ScorePercentage => SavedRubricTotal > 0 && EnteredRubricTotal is { } total
            ? (total / SavedRubricTotal).ToString("0.##%", CultureInfo.CurrentCulture)
            : "Unavailable";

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
        OnPropertyChanged(nameof(HasTotalOnlyDecision));
        OnPropertyChanged(nameof(ResultStatus));
        OnPropertyChanged(nameof(ResultInitials));
        OnPropertyChanged(nameof(AiScoreLabel));
        OnPropertyChanged(nameof(AiPointsBreakdown));
        OnPropertyChanged(nameof(AttemptDuration));
        OnPropertyChanged(nameof(StartedDisplay));
        OnPropertyChanged(nameof(SubmittedDisplay));
        OnPropertyChanged(nameof(ReviewedDisplay));
    }

    [RelayCommand]
    private Task LoadRosterAsync() => RunAsync(() => ReadRosterAsync(Roster?.Page ?? 1, refresh: true));

    [RelayCommand]
    private Task PreviousPageAsync() => RunAsync(() =>
        HasPreviousPage ? ReadRosterAsync(Roster!.Page - 1) : Task.CompletedTask);

    [RelayCommand]
    private Task NextPageAsync() => RunAsync(() =>
        HasNextPage ? ReadRosterAsync(Roster!.Page + 1) : Task.CompletedTask);

    private async Task ReadRosterAsync(int page, bool refresh = false)
    {
        if (results is null || ActiveAssessment is not { } item) return;
        if (rosterQueries is not null)
        {
            int version = ++rosterQueryVersion;
            var status = RosterStatusIndex is >= 1 and <= 3 ? (AttemptStatus?)(RosterStatusIndex - 1) : null;
            var sort = RosterSortIndex switch
            {
                1 => RosterSort.NameDescending,
                2 => RosterSort.StatusAscending,
                _ => RosterSort.NameAscending
            };
            var roster = await rosterQueries.GetRosterAsync(item.Id, new AssessmentRosterQuery(page, RosterSearch, status, sort));
            int lastPage = Math.Max(1, (int)Math.Ceiling((double)roster.FilteredTotalStudents / AssessmentRosterPage.PageSize));
            if (page > lastPage)
                roster = await rosterQueries.GetRosterAsync(item.Id, new AssessmentRosterQuery(lastPage, RosterSearch, status, sort));
            if (version == rosterQueryVersion && ActiveAssessment?.Id == item.Id)
                Roster = roster;
            return;
        }
        if (refresh || allRosterStudents is null)
            (allRosterCounts, allRosterStudents) = await ReadAllRosterRowsAsync(item.Id);
        ApplyRosterControls(page);
    }

    private async Task<(AttemptCounts, IReadOnlyList<StudentAssessmentRow>)> ReadAllRosterRowsAsync(Guid assessmentId)
    {
        var first = await results!.GetRosterAsync(assessmentId, 1);
        var rows = new List<StudentAssessmentRow>(first.Students);
        for (int page = 2; (long)(page - 1) * AssessmentRosterPage.PageSize < first.TotalStudents; page++)
        {
            var next = await results.GetRosterAsync(assessmentId, page);
            rows.AddRange(next.Students);
        }
        return (first.Counts, rows);
    }

    partial void OnRosterSearchChanged(string value) => RefreshRosterControls();
    partial void OnRosterStatusIndexChanged(int value) => RefreshRosterControls();
    partial void OnRosterSortIndexChanged(int value) => RefreshRosterControls();

    private async void RefreshRosterControls()
    {
        if (rosterQueries is null)
        {
            ApplyRosterControls(1);
            return;
        }
        if (Busy || !OnAssessment || ActiveAssessment is not { } assessment) return;

        int version = ++rosterQueryVersion;
        await Task.Delay(250);
        if (version == rosterQueryVersion && ActiveAssessment?.Id == assessment.Id && OnAssessment)
            await RunAsync(() => ReadRosterAsync(1));
    }

    private void ResetRosterControls()
    {
        RosterSearch = "";
        RosterStatusIndex = RosterSortIndex = 0;
    }

    private void ApplyRosterControls(int page)
    {
        if (allRosterCounts is not { } counts || allRosterStudents is not { } source) return;
        string search = RosterSearch?.Trim() ?? "";
        var matches = source.Where(row =>
            row.StudentName.Contains(search, StringComparison.CurrentCultureIgnoreCase) &&
            (RosterStatusIndex <= 0 || (int)row.Status == RosterStatusIndex - 1));
        var sorted = RosterSortIndex switch
        {
            1 => matches.OrderByDescending(row => row.StudentName, StringComparer.CurrentCultureIgnoreCase),
            2 => matches.OrderBy(row => row.Status).ThenBy(row => row.StudentName, StringComparer.CurrentCultureIgnoreCase),
            _ => matches.OrderBy(row => row.StudentName, StringComparer.CurrentCultureIgnoreCase)
        };
        var students = sorted.ThenBy(row => row.StudentId).ToArray();
        page = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling((double)students.Length / AssessmentRosterPage.PageSize)));
        Roster = new AssessmentRosterPage(counts, page, source.Count,
            students.Skip((page - 1) * AssessmentRosterPage.PageSize).Take(AssessmentRosterPage.PageSize).ToArray())
            { FilteredTotalStudents = students.Length };
    }

    [RelayCommand]
    private Task OpenResultAsync(StudentAssessmentRow? row) => RunAsync(async () =>
    {
        if (results is null || ActiveAssessment is not { } item || row is null) return;
        Result = await results.GetAsync(item.Id, row.StudentId);
        ResultTabIndex = 0;
        LoadRubricScores(Result);
        Feedback = Result.Decision?.Feedback ?? "";
        Navigate(Screen.Result, "Assessment Result", item.Title);
    });

    [RelayCommand]
    private Task BackToAssessmentAsync() => RunAsync(async () =>
    {
        if (ActiveAssessment is not { } item) return;
        Result = null;
        RubricScoreRows = [];
        Feedback = "";
        Navigate(Screen.Assessment, item.Title, ActiveClass?.SectionName);
        await ReadRosterAsync(Roster?.Page ?? 1, refresh: true);
    });

    private void LoadRubricScores(StudentAssessmentResult result)
    {
        var saved = result.Decision?.CriterionScores;
        RubricScoreRows = result.Rubric.Select(criterion =>
        {
            decimal? initialScore = null;
            if (saved is not null && criterion.CriterionId is { } id && saved.TryGetValue(id, out var points))
                initialScore = points;
            else if (result.Decision is null)
                initialScore = criterion.AvailableSuggestedPoints;
            var row = new RubricScoreRow(criterion, initialScore);
            row.PropertyChanged += (_, _) =>
            {
                OnPropertyChanged(nameof(RubricScoreTotal));
                OnPropertyChanged(nameof(ScorePercentage));
            };
            return row;
        }).ToArray();
    }

    [RelayCommand]
    private Task SaveDecisionAsync() => RunAsync(async () =>
    {
        if (results is null || !CanReview || Result is not { SessionId: { } id } result) return;
        if (EnteredRubricTotal is not { } points || RubricScoreRows.Any(row => row.CriterionId is null))
        {
            ResultTabIndex = 1;
            throw new TeacherRequestException("Enter a valid score within the maximum for every criterion.");
        }
        var scores = RubricScoreRows.ToDictionary(row => row.CriterionId!.Value, row => row.ValidScore!.Value);

        string? comments = Feedback.Length == 0 ? null : Feedback;
        var saved = await results.SaveDecisionAsync(id, new SaveTeacherDecision(points, comments) { CriterionScores = scores });
        Result = result with { Decision = saved, Student = result.Student with { Reviewed = true } };
        Feedback = saved.Feedback ?? "";
        Notice = "Teacher decision saved.";
    });
}
