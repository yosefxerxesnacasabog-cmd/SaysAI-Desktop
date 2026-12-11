using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Desktop.ViewModels;

public partial class WorkspaceViewModel
{
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");
    private static readonly string[] DeadlineTimeFormats = ["h:mm tt", "h:mmtt", "h tt", "htt"];
    private readonly IAssessments? assessments;
    private readonly IAssessmentDeletion deletion;
    private readonly IAssessmentDetails? assessmentDetails;
    private readonly IClassEnrollments? classEnrollments;
    private readonly IAssessmentMaterials? assessmentMaterials;

    [ObservableProperty] private ClassSectionDetails? activeClass;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VisibleAssessments)), NotifyPropertyChangedFor(nameof(IsEmptyClasswork))]
    private IReadOnlyList<AssessmentSummary> assessmentList = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsEmptyClasswork))] private bool assessmentsLoaded;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VisibleAssessments)), NotifyPropertyChangedFor(nameof(HasAssessmentSearch))]
    private string assessmentSearch = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VisibleAssessments))] private int assessmentSortIndex;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VisibleClassStudents))] private IReadOnlyList<ClassStudentRow> classStudents = [];
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VisibleClassStudents))] private string peopleSearch = "";
    [ObservableProperty, NotifyPropertyChangedFor(nameof(VisibleClassStudents))] private int peopleSortIndex;
    [ObservableProperty] private string? classStudentsMessage;
    [ObservableProperty] private AssessmentSummary? activeAssessment;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SavedRubricTotal)), NotifyPropertyChangedFor(nameof(ScorePercentage))]
    private AssessmentDetails? assessmentContent;
    [ObservableProperty] private string assessmentTitle = "";
    [ObservableProperty] private string assessmentDescription = "";
    [ObservableProperty] private DateTimeOffset? deadlineDate;
    [ObservableProperty] private TimeSpan? deadlineTime;
    [ObservableProperty] private string deadlineTimeInput = "";
    [ObservableProperty] private string? assessmentTitleError;
    [ObservableProperty] private string? assessmentDescriptionError;
    [ObservableProperty] private string? deadlineError;
    [ObservableProperty] private string? questionsError;
    [ObservableProperty] private bool editingAssessment;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanUseWorkspace))] private AssessmentDeletePreview? deletePreview;
    [ObservableProperty] private string? deletePrompt;
    [ObservableProperty] private IReadOnlyList<ReusableRubricSummary> assessmentRubrics = [];
    [ObservableProperty] private ReusableRubricSummary? rubricToPreview;
    [ObservableProperty] private ReusableRubricDetails? selectedRubric;
    [ObservableProperty] private string? rubricSelectionError;
    [ObservableProperty] private bool loadingSelectedRubric;
    private int rubricSelectionVersion;

    public ObservableCollection<LearningMaterialInput> Materials { get; } = [];
    public string AttachmentLimitHint => LearningMaterialFiles.LimitHint;
    public ObservableCollection<QuestionDraft> Questions { get; } = [new()];
    public bool HasAssessments => assessments is not null;
    public bool UsingCustomCriteria => RubricToPreview is null;
    public IReadOnlyList<string> AssessmentSortOptions { get; } = ["Title A–Z", "Title Z–A", "Earliest deadline", "Latest deadline"];
    public IReadOnlyList<string> PeopleSortOptions { get; } = ["Name A–Z", "Name Z–A"];
    public bool HasAssessmentSearch => !string.IsNullOrWhiteSpace(AssessmentSearch);
    public bool IsEmptyClasswork => AssessmentsLoaded && AssessmentList.Count == 0;

    public IReadOnlyList<ClassStudentRow> VisibleClassStudents
    {
        get
        {
            var matches = ClassStudents.Where(student => student.StudentName.Contains(PeopleSearch.Trim(), StringComparison.CurrentCultureIgnoreCase));
            var ordered = PeopleSortIndex == 1
                ? matches.OrderByDescending(student => student.StudentName, StringComparer.CurrentCultureIgnoreCase)
                : matches.OrderBy(student => student.StudentName, StringComparer.CurrentCultureIgnoreCase);
            return ordered.ThenBy(student => student.StudentId).ToArray();
        }
    }
    public IReadOnlyList<AssessmentSummary> VisibleAssessments
    {
        get
        {
            string search = AssessmentSearch?.Trim() ?? "";
            var matches = AssessmentList.Where(item => item.Title.Contains(search, StringComparison.CurrentCultureIgnoreCase));
            return (AssessmentSortIndex switch
            {
                1 => matches.OrderByDescending(item => item.Title, StringComparer.CurrentCultureIgnoreCase),
                2 => matches.OrderBy(item => item.Deadline),
                3 => matches.OrderByDescending(item => item.Deadline),
                _ => matches.OrderBy(item => item.Title, StringComparer.CurrentCultureIgnoreCase)
            }).ThenBy(item => item.Id).ToArray();
        }
    }
    public decimal SavedRubricTotal => AssessmentContent?.Criteria.Sum(criterion => criterion.MaxPoints) ?? 0;
    public string? DeadlineDisplay => ActiveAssessment is { } item ? FormatManila(item.Deadline) : null;

    public decimal SelectedRubricTotal => SelectedRubric?.Criteria.Sum(criterion => criterion.MaxPoints) ?? 0;
    partial void OnSelectedRubricChanged(ReusableRubricDetails? value) => OnPropertyChanged(nameof(SelectedRubricTotal));
    partial void OnActiveAssessmentChanged(AssessmentSummary? value) => OnPropertyChanged(nameof(DeadlineDisplay));
    partial void OnAssessmentTitleChanged(string value) => AssessmentTitleError = null;
    partial void OnAssessmentDescriptionChanged(string value) => AssessmentDescriptionError = null;
    public DateTime? CalendarDeadlineDate
    {
        get => DeadlineDate?.Date;
        set => DeadlineDate = value is { } date
            ? new DateTimeOffset(DateTime.SpecifyKind(date.Date, DateTimeKind.Unspecified), Manila.GetUtcOffset(date.Date))
            : null;
    }

    partial void OnDeadlineDateChanged(DateTimeOffset? value)
    {
        DeadlineError = null;
        OnPropertyChanged(nameof(CalendarDeadlineDate));
    }

    partial void OnDeadlineTimeChanged(TimeSpan? value) => DeadlineTimeInput = FormatDeadlineTime(value);
    partial void OnDeadlineTimeInputChanged(string value) => DeadlineError = null;

    [RelayCommand]
    private void UseDeadlineTime(string time) => DeadlineTimeInput = time;

    private static string FormatDeadlineTime(TimeSpan? time) => time is { } value
        ? DateTime.MinValue.Add(value).ToString("h:mm tt", CultureInfo.InvariantCulture)
        : "";

    private TimeSpan? EnteredDeadlineTime
    {
        get
        {
            string input = DeadlineTimeInput?.Trim() ?? "";
            if (input == FormatDeadlineTime(DeadlineTime)) return DeadlineTime;
            return DateTime.TryParseExact(input, DeadlineTimeFormats, CultureInfo.InvariantCulture,
                DateTimeStyles.AllowWhiteSpaces, out DateTime time) ? time.TimeOfDay : null;
        }
    }

    internal static string FormatManila(DateTimeOffset value) =>
        TimeZoneInfo.ConvertTime(value, Manila).ToString("MMMM d, yyyy 'at' h:mm tt", CultureInfo.GetCultureInfo("en-PH")) + " (Manila time)";

    [RelayCommand]
    private Task OpenClassAsync(ClassSectionDetails? section) => RunAsync(async () =>
    {
        if (section is null) return;
        if (ActiveClass?.Id != section.Id)
        {
            PeopleSearch = "";
            PeopleSortIndex = 0;
            ClassStudents = [];
        }
        ClearClassDraft();
        ActiveClass = section;
        AssessmentSearch = "";
        AssessmentSortIndex = 0;
        await LoadAssessmentsAsync();
    });

    [RelayCommand]
    private Task OpenAssessmentsAsync() => RunAsync(LoadAssessmentsAsync);

    [RelayCommand]
    private void ClearAssessmentSearch() => AssessmentSearch = "";

    [RelayCommand]
    private Task OpenClassStudentsAsync() => RunAsync(async () =>
    {
        if (ActiveClass is not { } section) return;
        Navigate(Screen.Students, section.SectionName, $"{section.Subject} · Grade {section.GradeLevel}");
        ClassStudents = [];
        ClassStudentsMessage = null;
        if (classEnrollments is not null)
        {
            ClassStudents = await classEnrollments.ListAsync(section.Id);
        }
        else if (results is not null && AssessmentList.FirstOrDefault() is { } assessment)
        {
            var (_, students) = await ReadAllRosterRowsAsync(assessment.Id);
            ClassStudents = students.OrderBy(student => student.StudentName, StringComparer.CurrentCultureIgnoreCase)
                .Select(student => new ClassStudentRow(student.StudentId, student.StudentName)).ToArray();
        }
        if (ClassStudents.Count == 0)
            ClassStudentsMessage = "No students are enrolled in this class.";
    });

    [RelayCommand]
    private Task OpenDraftMaterialAsync(LearningMaterialInput? material) => RunAsync(async () =>
    {
        if (material is not null && saveMaterial is not null)
            await saveMaterial(material);
    });

    private async Task LoadAssessmentsAsync()
    {
        if (ActiveClass is not { } section) return;
        ClearAssessmentSelection();
        Navigate(Screen.Assessments, section.SectionName, $"{section.Subject} · Grade {section.GradeLevel}");
        AssessmentsLoaded = false;
        AssessmentList = [];
        if (assessments is null) return;
        AssessmentList = await assessments.ListAsync(section.Id);
        AssessmentsLoaded = true;
    }

    [RelayCommand]
    private Task AddAssessmentAsync() => RunAsync(async () =>
    {
        if (ActiveClass is null) return;
        AssessmentTitle = AssessmentDescription = "";
        Questions.Clear();
        Questions.Add(new QuestionDraft());
        ClearAssessmentErrors();
        DeadlineDate = null;
        DeadlineTime = null;
        DeadlineTimeInput = "";
        CriteriaEditor = new CriteriaEditor();
        Materials.Clear();
        UseCustomCriteria();
        AssessmentRubrics = [];
        Navigate(Screen.NewAssessment, "Create New Oral Assessment", "Set up the assessment, scoring rubric, and questions.");
        await LoadRubricChoicesAsync();
    });

    [RelayCommand]
    private Task ReloadRubricChoicesAsync() => RunAsync(LoadRubricChoicesAsync);

    private async Task LoadRubricChoicesAsync()
    {
        var currentId = RubricToPreview?.Id;
        AssessmentRubrics = await rubrics.ListAsync();
        RubricToPreview = AssessmentRubrics.FirstOrDefault(item => item.Id == currentId);
    }

    partial void OnRubricToPreviewChanged(ReusableRubricSummary? value)
    {
        OnPropertyChanged(nameof(UsingCustomCriteria));
        SelectedRubric = null;
        RubricSelectionError = null;
        int version = ++rubricSelectionVersion;
        LoadingSelectedRubric = value is not null;
        if (value is not null)
            _ = LoadSelectedRubricAsync(value.Id, version);
    }

    private async Task LoadSelectedRubricAsync(Guid rubricId, int version)
    {
        try
        {
            var rubric = await rubrics.GetAsync(rubricId);
            if (version == rubricSelectionVersion)
                SelectedRubric = rubric;
        }
        catch (Exception exception)
        {
            if (version == rubricSelectionVersion)
                RubricSelectionError = exception is TeacherRequestException
                    ? exception.Message : "Could not load this rubric. Switch to custom criteria or select the rubric again.";
        }
        finally
        {
            if (version == rubricSelectionVersion)
                LoadingSelectedRubric = false;
        }
    }

    [RelayCommand]
    private void UseCustomCriteria()
    {
        SelectedRubric = null;
        RubricToPreview = null;
    }

    [RelayCommand]
    private Task AddMaterialsAsync() => RunAsync(async () =>
    {
        foreach (var material in await pickMaterials(Materials.Sum(material => (long)material.Content.Length)))
            Materials.Add(material);
    });

    [RelayCommand]
    private void RemoveMaterial(LearningMaterialInput material) => Materials.Remove(material);

    [RelayCommand]
    private void AddQuestion()
    {
        QuestionsError = null;
        Questions.Add(new QuestionDraft());
    }

    [RelayCommand]
    private void RemoveQuestion(QuestionDraft? question)
    {
        if (question is not null)
            Questions.Remove(question);
    }

    [RelayCommand]
    private Task SaveAssessmentAsync() => RunAsync(async () =>
    {
        if (assessments is null || ActiveClass is null)
            throw new TeacherRequestException("Assessment creation is waiting for the assessment service.");
        if (RubricToPreview is { } choice && choice.Id != SelectedRubric?.Id)
            throw new TeacherRequestException("Wait for the selected rubric to load or switch to custom criteria.");

        AssessmentTitleError = string.IsNullOrWhiteSpace(AssessmentTitle) ? "Title is required." : null;
        ValidateDescriptionAndDeadline();
        QuestionsError = Questions.Count == 0 ? "Add at least one question." : null;
        foreach (var question in Questions)
            question.Error = string.IsNullOrWhiteSpace(question.Text) ? "Question is required." : null;
        var criteria = SelectedRubric?.Criteria ?? CriteriaEditor.Validate();
        if (AssessmentTitleError is not null || AssessmentDescriptionError is not null || DeadlineError is not null ||
            QuestionsError is not null || Questions.Any(question => question.Error is not null) || criteria is null)
        {
            Error = "Review the highlighted fields before saving.";
            return;
        }

        var questions = Questions.Select(question => new AssessmentQuestionInput(question.Text.Trim())).ToArray();
        var request = new CreateAssessment(AssessmentTitle.Trim(), AssessmentDescription.Trim(), ReadDeadline(),
            criteria, questions, Materials.ToArray());
        if (SelectedRubric is { } savedRubric && assessments is not DevelopmentAssessments)
            request = request with { Criteria = [], ReusableRubricId = savedRubric.Id };
        var saved = await assessments.CreateAsync(ActiveClass.Id, request);
        AssessmentList = [.. AssessmentList, saved];
        Materials.Clear();
        await ShowAssessmentAsync(saved);
        Notice = "Assessment saved.";
        await ReadRosterAsync(1);
    });

    [RelayCommand]
    private Task OpenAssessmentAsync(AssessmentSummary? assessment) => RunAsync(async () =>
    {
        if (assessment is null) return;
        await ShowAssessmentAsync(assessment);
        await ReadRosterAsync(1);
    });

    private async Task ShowAssessmentAsync(AssessmentSummary item)
    {
        ClearAssessmentSelection();
        ActiveAssessment = item;
        Navigate(Screen.Assessment, item.Title, ActiveClass?.SectionName);
        ResetRosterControls();
        if (assessments is DevelopmentAssessments demo)
        {
            var input = demo.GetContent(item.Id);
            AssessmentContent = new AssessmentDetails(item,
                input.Criteria.Select((row, index) => new AssessmentCriterionDetails(Guid.Empty, index + 1,
                    row.Name, row.Description, row.MaxPoints)).ToArray(),
                input.Questions.Select((row, index) => new AssessmentQuestionDetails(Guid.Empty, index + 1, row.Text)).ToArray(),
                input.Materials.Select((row, index) => new LearningMaterialMetadata(new Guid(index + 1, 0, 0, new byte[8]),
                    row.FileName, row.ContentType, row.Content.Length)).ToArray());
        }
        else if (assessmentDetails is not null)
        {
            AssessmentContent = await assessmentDetails.GetAsync(item.Id);
            ActiveAssessment = AssessmentContent.Assessment;
        }
    }

    [RelayCommand]
    private Task OpenMaterialAsync(LearningMaterialMetadata? material) => RunAsync(async () =>
    {
        if (material is null || ActiveAssessment is not { } item) return;
        if (saveMaterial is null)
            throw new TeacherRequestException("Reference files are unavailable.");
        if (assessmentMaterials is not null)
        {
            var content = await assessmentMaterials.GetAsync(item.Id, material.Id);
            await saveMaterial(new LearningMaterialInput(content.FileName, content.ContentType, content.Content));
            return;
        }
        if (assessments is DevelopmentAssessments demo && AssessmentContent is { } details)
        {
            var index = Array.IndexOf(details.Materials.ToArray(), material);
            if (index >= 0)
                await saveMaterial(demo.GetContent(item.Id).Materials[index]);
        }
    });

    [RelayCommand]
    private void EditAssessment()
    {
        if (ActiveAssessment is not { } item) return;
        var local = TimeZoneInfo.ConvertTime(item.Deadline, Manila);
        AssessmentDescription = item.Description;
        DeadlineDate = local;
        DeadlineTime = local.TimeOfDay;
        DeadlineTimeInput = FormatDeadlineTime(DeadlineTime);
        ClearAssessmentErrors();
        EditingAssessment = true;
    }

    [RelayCommand]
    private void CancelEdit() => EditingAssessment = false;

    [RelayCommand]
    private Task SaveEditAsync() => RunAsync(async () =>
    {
        if (assessments is null || ActiveAssessment is not { } item) return;
        ValidateDescriptionAndDeadline();
        if (AssessmentDescriptionError is not null || DeadlineError is not null)
            return;
        var saved = await assessments.EditAsync(item.Id, new EditAssessment(AssessmentDescription.Trim(), ReadDeadline()));
        ActiveAssessment = saved;
        AssessmentList = AssessmentList.Select(assessment => assessment.Id == item.Id ? saved : assessment).ToArray();
        EditingAssessment = false;
        Notice = "Description and deadline saved.";
    });

    [RelayCommand]
    private Task PreviewDeleteAsync() => RunAsync(async () =>
    {
        if (ActiveAssessment is not { } item) return;
        SetDeletePreview(await deletion.PreviewAsync(item.Id), changed: false);
    });

    [RelayCommand]
    private void CancelDelete()
    {
        DeletePreview = null;
        DeletePrompt = null;
        Error = null;
    }

    [RelayCommand]
    private Task ConfirmDeleteAsync() => RunAsync(async () =>
    {
        if (DeletePreview is not { } preview) return;
        var current = await deletion.ConfirmAsync(preview);
        if (current is not null)
        {
            SetDeletePreview(current, changed: true);
            return;
        }

        ClearAssessmentSelection();
        try
        {
            await LoadAssessmentsAsync();
        }
        finally
        {
            Notice = "Assessment deleted.";
        }
    });

    private void SetDeletePreview(AssessmentDeletePreview preview, bool changed)
    {
        DeletePreview = preview;
        string prefix = changed ? "The affected answers changed. Review the updated impact. " : "";
        DeletePrompt = $"{prefix}Students with saved answers: {preview.AnsweredStudentCount}. " +
            "Deleting this assessment permanently removes its questions, materials, criteria, and student results.";
    }

    private void ValidateDescriptionAndDeadline()
    {
        AssessmentDescriptionError = string.IsNullOrWhiteSpace(AssessmentDescription) ? "Description is required." : null;
        DeadlineError = DeadlineDate is null ? "Choose a deadline date."
            : EnteredDeadlineTime is null ? "Enter a time with AM or PM, such as 3:30 PM."
            : null;
    }

    private void ClearAssessmentErrors() => AssessmentTitleError = AssessmentDescriptionError = DeadlineError = QuestionsError = null;

    private DateTimeOffset ReadDeadline()
    {
        var local = DeadlineDate!.Value.Date + EnteredDeadlineTime!.Value;
        return new DateTimeOffset(local, Manila.GetUtcOffset(local)).ToUniversalTime();
    }

    private void ClearAssessmentSelection()
    {
        ActiveAssessment = null;
        AssessmentContent = null;
        EditingAssessment = false;
        DeletePreview = null;
        DeletePrompt = null;
        Roster = null;
        allRosterStudents = null;
        allRosterCounts = null;
        Result = null;
        RubricScoreRows = [];
    }

    private void ResetAssessmentWorkspace()
    {
        ClearAssessmentSelection();
        ActiveClass = null;
        AssessmentList = [];
        AssessmentRubrics = [];
        UseCustomCriteria();
        Materials.Clear();
        CriteriaEditor = new CriteriaEditor();
        AssessmentTitle = AssessmentDescription = Feedback = "";
        Questions.Clear();
        ClearAssessmentErrors();
    }
}

public partial class QuestionDraft : ViewModelBase
{
    [ObservableProperty] private string text = "";
    [ObservableProperty] private string? error;

    partial void OnTextChanged(string value) => Error = null;
}
