using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Desktop.ViewModels;

public partial class WorkspaceViewModel : ViewModelBase
{
    private enum Screen { SignIn, Register, Classes, Rubrics, NewRubric, Rubric, Assessments, NewAssessment, Assessment, Result, Students }

    private Screen screen;
    private readonly Func<string, Task> copyText;
    private readonly Func<long, Task<LearningMaterialInput[]>> pickMaterials;
    private readonly Func<Task<TeacherIdentity>>? enterPreview;
    private readonly Func<LearningMaterialInput, Task>? saveMaterial;

    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanUseWorkspace), nameof(ShowWorkspaceFooter))] private bool busy;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowWorkspaceFooter))] private string? error;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowWorkspaceFooter))] private string? notice;
    [ObservableProperty] private string heading = "Teacher sign-in";
    [ObservableProperty] private string? subtitle;
    [ObservableProperty] private TeacherIdentity? teacher;

    public WorkspaceViewModel(
        ITeacherAccounts accounts, IClassSections sections, IReusableRubrics rubrics, IAssessmentDeletion deletion,
        IAssessments? assessments, IAssessmentResults? results, bool developmentData, bool databaseConfigured,
        Func<string, Task> copyText, Func<long, Task<LearningMaterialInput[]>> pickMaterials,
        Func<Task<TeacherIdentity>>? enterPreview = null,
        IAssessmentDetails? assessmentDetails = null, IAssessmentEvidenceImport? evidenceImport = null,
        Func<Task<string?>>? pickEvidence = null, Func<LearningMaterialInput, Task>? saveMaterial = null,
        IClassEnrollments? classEnrollments = null, IAssessmentMaterials? assessmentMaterials = null,
        IAssessmentRosterQueries? rosterQueries = null)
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
        this.enterPreview = enterPreview;
        this.assessmentDetails = assessmentDetails;
        this.evidenceImport = evidenceImport;
        this.pickEvidence = pickEvidence;
        this.saveMaterial = saveMaterial;
        this.classEnrollments = classEnrollments;
        this.assessmentMaterials = assessmentMaterials;
        this.rosterQueries = rosterQueries;
        CriteriaEditor = new CriteriaEditor();
    }

    public bool IsDevelopmentData { get; }
    public bool DatabaseConfigured { get; }
    public bool IsPreview => enterPreview is not null;
    public bool ShowDatabaseSetup => !IsPreview && !DatabaseConfigured;
    public bool CanAuthenticate => !IsPreview && DatabaseConfigured;
    public string SignOutLabel => IsPreview ? "Preview sign-in screen" : "Sign out";
    public bool IsSignedIn => Teacher is not null;
    public bool CanUseWorkspace => !Busy && !AddingClass && DeletePreview is null;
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
    public bool OnClassStudents => screen == Screen.Students;
    public bool OnClassWorkspace => OnAssessments || OnClassStudents;
    public bool OnClassNavigation => OnAssessmentNavigation || OnClassStudents;
    public bool ShowWorkspaceFooter => OnClasses || OnAssessments || Busy || Error is not null || Notice is not null;
    public ICommand? HeaderBackCommand => screen switch
    {
        Screen.Assessments or Screen.Students => OpenClassesCommand,
        Screen.NewAssessment or Screen.Assessment => OpenAssessmentsCommand,
        Screen.Result => BackToAssessmentCommand,
        Screen.NewRubric or Screen.Rubric => OpenRubricsCommand,
        _ => null
    };
    public string? HeaderBackLabel => screen switch
    {
        Screen.Assessments or Screen.Students => "Back to Home",
        Screen.NewAssessment or Screen.Assessment => "Back to assessments",
        Screen.Result => "Back to assessment",
        Screen.NewRubric or Screen.Rubric => "Back to rubrics",
        _ => null
    };
    public bool OnAssessmentNavigation => OnAssessments || OnNewAssessment || OnAssessment || OnResult;
    public bool OnRubricNavigation => OnRubrics || OnNewRubric || OnRubric;
    public string TeacherName => Teacher is { } identity ? $"{identity.FirstName} {identity.LastName}" : "";
    public string TeacherInitials => Teacher is { } identity
        ? Initials($"{identity.FirstName} {identity.LastName}")
        : "";

    internal static string Initials(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return "";
        return (words.Length == 1 ? words[0][..1] : $"{words[0][0]}{words[^1][0]}").ToUpperInvariant();
    }

    partial void OnTeacherChanged(TeacherIdentity? value)
    {
        OnPropertyChanged(nameof(IsSignedIn));
        OnPropertyChanged(nameof(TeacherName));
        OnPropertyChanged(nameof(TeacherInitials));
    }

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
        nameof(OnAssessment), nameof(OnResult), nameof(OnAssessmentNavigation), nameof(OnRubricNavigation),
        nameof(OnClassStudents), nameof(OnClassWorkspace), nameof(OnClassNavigation),
        nameof(HeaderBackCommand), nameof(HeaderBackLabel), nameof(ShowWorkspaceFooter)
    ];

    private async Task RunAsync(Func<Task> operation)
    {
        if (Busy) return;
        Error = null;
        Notice = null;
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
