using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Desktop.ViewModels;

public partial class WorkspaceViewModel
{
    private static readonly TimeZoneInfo Manila = TimeZoneInfo.FindSystemTimeZoneById("Asia/Manila");
    private readonly IAssessments? assessments;
    private readonly IAssessmentDeletion deletion;
    private readonly IAssessmentDetails? assessmentDetails;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDashboardAssessments))]
    private ClassSectionDetails? activeClass;
    [ObservableProperty] private IReadOnlyList<AssessmentSummary> assessmentList = [];
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasDashboardAssessments))]
    private bool assessmentsLoaded;
    [ObservableProperty] private AssessmentSummary? activeAssessment;
    [ObservableProperty] private AssessmentDetails? assessmentContent;
    [ObservableProperty] private string assessmentTitle = "";
    [ObservableProperty] private string assessmentDescription = "";
    [ObservableProperty] private DateTimeOffset? deadlineDate;
    [ObservableProperty] private TimeSpan? deadlineTime;
    [ObservableProperty] private string? assessmentTitleError;
    [ObservableProperty] private string? assessmentDescriptionError;
    [ObservableProperty] private string? deadlineError;
    [ObservableProperty] private string? questionsError;
    [ObservableProperty] private bool editingAssessment;
    [ObservableProperty] private AssessmentDeletePreview? deletePreview;
    [ObservableProperty] private string? deletePrompt;
    [ObservableProperty] private IReadOnlyList<ReusableRubricSummary> assessmentRubrics = [];
    [ObservableProperty] private ReusableRubricSummary? rubricToPreview;
    [ObservableProperty] private ReusableRubricDetails? selectedRubric;

    public ObservableCollection<LearningMaterialInput> Materials { get; } = [];
    public string AttachmentLimitHint => LearningMaterialFiles.LimitHint;
    public ObservableCollection<QuestionDraft> Questions { get; } = [new()];
    public bool HasAssessments => assessments is not null;
    public bool UsingCustomCriteria => SelectedRubric is null;
    public string? DeadlineDisplay => ActiveAssessment is { } item ? FormatManila(item.Deadline) : null;

    partial void OnSelectedRubricChanged(ReusableRubricDetails? value) => OnPropertyChanged(nameof(UsingCustomCriteria));
    partial void OnActiveAssessmentChanged(AssessmentSummary? value) => OnPropertyChanged(nameof(DeadlineDisplay));
    partial void OnAssessmentTitleChanged(string value) => AssessmentTitleError = null;
    partial void OnAssessmentDescriptionChanged(string value) => AssessmentDescriptionError = null;
    partial void OnDeadlineDateChanged(DateTimeOffset? value) => DeadlineError = null;
    partial void OnDeadlineTimeChanged(TimeSpan? value) => DeadlineError = null;

    internal static string FormatManila(DateTimeOffset value) => TimeZoneInfo.ConvertTime(value, Manila).ToString("f") + " (Manila)";

    [RelayCommand]
    private Task OpenClassAsync(ClassSectionDetails? section) => RunAsync(async () =>
    {
        if (section is null) return;
        ActiveClass = section;
        await LoadAssessmentsAsync();
    });

    [RelayCommand]
    private Task OpenAssessmentsAsync() => RunAsync(LoadAssessmentsAsync);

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
        AssessmentRubrics = await rubrics.ListAsync();
        RubricToPreview = AssessmentRubrics.FirstOrDefault(item => item.Id == SelectedRubric?.Id);
    }

    [RelayCommand]
    private Task PreviewRubricAsync() => RunAsync(async () =>
    {
        if (RubricToPreview is not { } choice)
            throw new TeacherRequestException("Choose a rubric to preview.");

        SelectedRubric = await rubrics.GetAsync(choice.Id);
    });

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
            throw new TeacherRequestException("Preview the newly selected rubric or switch to custom criteria before saving.");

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
        if (assessments is DevelopmentAssessments demo)
        {
            var input = demo.GetContent(item.Id);
            AssessmentContent = new AssessmentDetails(item,
                input.Criteria.Select((row, index) => new AssessmentCriterionDetails(Guid.Empty, index + 1,
                    row.Name, row.Description, row.MaxPoints)).ToArray(),
                input.Questions.Select((row, index) => new AssessmentQuestionDetails(Guid.Empty, index + 1, row.Text)).ToArray(),
                input.Materials.Select(row => new LearningMaterialMetadata(Guid.Empty, row.FileName,
                    row.ContentType, row.Content.Length)).ToArray());
        }
        else if (assessmentDetails is not null)
        {
            AssessmentContent = await assessmentDetails.GetAsync(item.Id);
            ActiveAssessment = AssessmentContent.Assessment;
        }
    }

    [RelayCommand]
    private void EditAssessment()
    {
        if (ActiveAssessment is not { } item) return;
        var local = TimeZoneInfo.ConvertTime(item.Deadline, Manila);
        AssessmentDescription = item.Description;
        DeadlineDate = local;
        DeadlineTime = local.TimeOfDay;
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
        ActiveAssessment = await assessments.EditAsync(item.Id, new EditAssessment(AssessmentDescription.Trim(), ReadDeadline()));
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
        DeadlineError = DeadlineDate is null || DeadlineTime is null ? "Select a deadline date and time in Manila." : null;
    }

    private void ClearAssessmentErrors() => AssessmentTitleError = AssessmentDescriptionError = DeadlineError = QuestionsError = null;

    private DateTimeOffset ReadDeadline()
    {
        var local = DeadlineDate!.Value.Date + DeadlineTime!.Value;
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
        Result = null;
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
        AssessmentTitle = AssessmentDescription = Feedback = FinalPoints = "";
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
