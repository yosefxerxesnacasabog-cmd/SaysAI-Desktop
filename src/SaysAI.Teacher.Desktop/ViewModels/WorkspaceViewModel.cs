using System;
using System.Diagnostics;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Desktop.ViewModels;

public partial class WorkspaceViewModel : ViewModelBase
{
    private enum Screen { SignIn, Register, Classes, Rubrics, NewRubric, Rubric, Assessments, NewAssessment, Assessment, Result }

    private Screen screen;
    private readonly Func<string, Task> copyText;
    private readonly Func<Task<LearningMaterialInput[]>> pickMaterials;

    [ObservableProperty] private bool busy;
    [ObservableProperty] private string? error;
    [ObservableProperty] private string? notice;
    [ObservableProperty] private string heading = "Teacher sign-in";
    [ObservableProperty] private string? subtitle;
    [ObservableProperty] private TeacherIdentity? teacher;

    public WorkspaceViewModel(
        ITeacherAccounts accounts, IClassSections sections, IReusableRubrics rubrics, IAssessmentDeletion deletion,
        IAssessments? assessments, IAssessmentResults? results, bool developmentData, bool databaseConfigured,
        Func<string, Task> copyText, Func<Task<LearningMaterialInput[]>> pickMaterials)
    {
        this.accounts = accounts;
        this.sections = sections;
        this.rubrics = rubrics;
        this.deletion = deletion;
        this.assessments = assessments;
        this.results = results;
        IsDevelopmentData = developmentData;
        DatabaseConfigured = databaseConfigured;
        this.copyText = copyText;
        this.pickMaterials = pickMaterials;
        CriteriaEditor = new CriteriaEditor();
    }

    public bool IsDevelopmentData { get; }
    public bool DatabaseConfigured { get; }
    public bool IsSignedIn => Teacher is not null;
    public bool OnSignIn => screen == Screen.SignIn;
    public bool OnRegistration => screen == Screen.Register;
    public bool OnClasses => screen == Screen.Classes;
    public bool OnRubrics => screen == Screen.Rubrics;
    public bool OnNewRubric => screen == Screen.NewRubric;
    public bool OnRubric => screen == Screen.Rubric;
    public bool OnAssessments => screen == Screen.Assessments;
    public bool OnNewAssessment => screen == Screen.NewAssessment;
    public bool OnAssessment => screen == Screen.Assessment;
    public bool OnResult => screen == Screen.Result;

    partial void OnTeacherChanged(TeacherIdentity? value) => OnPropertyChanged(nameof(IsSignedIn));

    private void Navigate(Screen target, string title, string? description = null)
    {
        screen = target;
        Heading = title;
        Subtitle = description;
        Error = null;
        Notice = null;
        foreach (string property in ScreenProperties)
            OnPropertyChanged(property);
    }

    private static readonly string[] ScreenProperties =
    [
        nameof(OnSignIn), nameof(OnRegistration), nameof(OnClasses), nameof(OnRubrics),
        nameof(OnNewRubric), nameof(OnRubric), nameof(OnAssessments), nameof(OnNewAssessment),
        nameof(OnAssessment), nameof(OnResult)
    ];

    private async Task RunAsync(Func<Task> operation)
    {
        if (Busy) return;
        Error = null;
        Notice = null;
        ClearRegistrationErrors();
        Busy = true;
        try
        {
            await operation();
        }
        catch (TeacherRequestException exception)
        {
            if (!ShowRegistrationError(exception))
                Error = exception.Message;
        }
        catch (Exception exception)
        {
            Trace.TraceError("SaysAI desktop operation failed ({0}).", exception.GetType().Name);
            Error = "The operation failed. Check that PostgreSQL is reachable and migrated, then try again.";
        }
        finally
        {
            Busy = false;
        }
    }
}
