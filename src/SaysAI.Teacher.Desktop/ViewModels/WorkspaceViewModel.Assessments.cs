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
    private readonly Dictionary<Guid, CreateAssessment> createdContent = [];

    [ObservableProperty] private ClassSectionDetails? activeClass;
    [ObservableProperty] private IReadOnlyList<AssessmentSummary> assessmentList = [];
    [ObservableProperty] private bool assessmentsLoaded;
    [ObservableProperty] private AssessmentSummary? activeAssessment;
    [ObservableProperty] private CreateAssessment? assessmentContent;
    [ObservableProperty] private string assessmentTitle = "";
    [ObservableProperty] private string assessmentDescription = "";
    [ObservableProperty] private DateTimeOffset? deadlineDate;
    [ObservableProperty] private TimeSpan? deadlineTime;
    [ObservableProperty] private string questionLines = "";
    [ObservableProperty] private bool editingAssessment;
    [ObservableProperty] private AssessmentDeletePreview? deletePreview;
    [ObservableProperty] private string? deletePrompt;
    [ObservableProperty] private IReadOnlyList<ReusableRubricSummary> assessmentRubrics = [];
    [ObservableProperty] private ReusableRubricSummary? rubricToPreview;
    [ObservableProperty] private ReusableRubricDetails? selectedRubric;

    public ObservableCollection<LearningMaterialInput> Materials { get; } = [];
    public bool HasAssessments => assessments is not null;
    public bool UsingCustomCriteria => SelectedRubric is null;
    public string? DeadlineDisplay => ActiveAssessment is { } item ? FormatManila(item.Deadline) : null;

    partial void OnSelectedRubricChanged(ReusableRubricDetails? value) => OnPropertyChanged(nameof(UsingCustomCriteria));
    partial void OnActiveAssessmentChanged(AssessmentSummary? value) => OnPropertyChanged(nameof(DeadlineDisplay));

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
        AssessmentTitle = AssessmentDescription = QuestionLines = "";
        DeadlineDate = null;
        DeadlineTime = null;
        CriteriaEditor = new CriteriaEditor();
        Materials.Clear();
        UseCustomCriteria();
        AssessmentRubrics = [];
        Navigate(Screen.NewAssessment, "Add assessment", ActiveClass.SectionName);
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
        foreach (var material in await pickMaterials())
            Materials.Add(material);
    });

    [RelayCommand]
    private void RemoveMaterial(LearningMaterialInput material) => Materials.Remove(material);

    [RelayCommand]
    private Task SaveAssessmentAsync() => RunAsync(async () =>
    {
        if (assessments is null || ActiveClass is null)
            throw new TeacherRequestException("Assessment creation is waiting for the assessment service.");
        if (string.IsNullOrWhiteSpace(AssessmentTitle))
            throw new TeacherRequestException("Enter an assessment title.");
        if (RubricToPreview is { } choice && choice.Id != SelectedRubric?.Id)
            throw new TeacherRequestException("Preview the newly selected rubric or switch to custom criteria before saving.");

        var questions = QuestionLines.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => new AssessmentQuestionInput(line)).ToArray();
        if (questions.Length == 0)
            throw new TeacherRequestException("Enter at least one question.");

        var request = new CreateAssessment(AssessmentTitle.Trim(), ReadDescription(), ReadDeadline(),
            SelectedRubric?.Criteria ?? CriteriaEditor.Read(), questions, Materials.ToArray());
        var saved = await assessments.CreateAsync(ActiveClass.Id, request);
        createdContent[saved.Id] = request;
        Materials.Clear();
        ShowAssessment(saved);
        Notice = "Assessment saved.";
        await ReadRosterAsync(1);
    });

    [RelayCommand]
    private Task OpenAssessmentAsync(AssessmentSummary? assessment) => RunAsync(async () =>
    {
        if (assessment is null) return;
        ShowAssessment(assessment);
        await ReadRosterAsync(1);
    });

    private void ShowAssessment(AssessmentSummary item)
    {
        ClearAssessmentSelection();
        ActiveAssessment = item;
        AssessmentContent = assessments is DevelopmentAssessments demo
            ? demo.GetContent(item.Id)
            : createdContent.GetValueOrDefault(item.Id);
        Navigate(Screen.Assessment, item.Title, ActiveClass?.SectionName);
    }

    [RelayCommand]
    private void EditAssessment()
    {
        if (ActiveAssessment is not { } item) return;
        var local = TimeZoneInfo.ConvertTime(item.Deadline, Manila);
        AssessmentDescription = item.Description;
        DeadlineDate = local;
        DeadlineTime = local.TimeOfDay;
        EditingAssessment = true;
    }

    [RelayCommand]
    private void CancelEdit() => EditingAssessment = false;

    [RelayCommand]
    private Task SaveEditAsync() => RunAsync(async () =>
    {
        if (assessments is null || ActiveAssessment is not { } item) return;
        ActiveAssessment = await assessments.EditAsync(item.Id, new EditAssessment(ReadDescription(), ReadDeadline()));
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

        createdContent.Remove(preview.AssessmentId);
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

    private string ReadDescription()
    {
        if (string.IsNullOrWhiteSpace(AssessmentDescription))
            throw new TeacherRequestException("Enter an assessment description.");
        return AssessmentDescription.Trim();
    }

    private DateTimeOffset ReadDeadline()
    {
        if (DeadlineDate is not { } date || DeadlineTime is not { } time)
            throw new TeacherRequestException("Select a deadline date and time in Manila.");
        var local = date.Date + time;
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
        AssessmentTitle = AssessmentDescription = QuestionLines = Feedback = FinalPoints = "";
        createdContent.Clear();
    }
}
