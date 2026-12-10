using System.Collections.Generic;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Desktop.ViewModels;

public partial class WorkspaceViewModel
{
    private readonly IReusableRubrics rubrics;
    [ObservableProperty] private IReadOnlyList<ReusableRubricSummary> rubricList = [];
    [ObservableProperty] private bool rubricsLoaded;
    [ObservableProperty] private string rubricTitle = "";
    [ObservableProperty] private ReusableRubricDetails? activeRubric;
    [ObservableProperty] private CriteriaEditor criteriaEditor;

    [RelayCommand]
    private Task OpenRubricsAsync() => RunAsync(async () =>
    {
        Navigate(Screen.Rubrics, "Rubric Library", "Save scoring criteria to use in future assessments.");
        RubricsLoaded = false;
        RubricList = [];
        RubricList = await rubrics.ListAsync();
        RubricsLoaded = true;
    });

    [RelayCommand]
    private void NewRubric()
    {
        RubricTitle = "";
        CriteriaEditor = new CriteriaEditor();
        Navigate(Screen.NewRubric, "New rubric", "Criteria are saved in the order shown.");
    }

    [RelayCommand]
    private Task SaveRubricAsync() => RunAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(RubricTitle))
            throw new TeacherRequestException("Enter a rubric title.");

        var criteria = CriteriaEditor.Validate();
        if (criteria is null)
        {
            Error = "Review the highlighted criteria before saving.";
            return;
        }
        ShowRubric(await rubrics.CreateAsync(new CreateReusableRubric(RubricTitle, criteria)));
        Notice = "Rubric saved to your library.";
    });

    [RelayCommand]
    private Task OpenRubricAsync(ReusableRubricSummary? rubric) => RunAsync(async () =>
    {
        if (rubric is not null)
            ShowRubric(await rubrics.GetAsync(rubric.Id));
    });

    private void ShowRubric(ReusableRubricDetails rubric)
    {
        ActiveRubric = rubric;
        Navigate(Screen.Rubric, rubric.Title, "Saved rubric");
    }
}
