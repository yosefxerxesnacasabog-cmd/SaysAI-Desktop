using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Desktop.ViewModels;

public partial class WorkspaceViewModel
{
    private readonly ITeacherAccounts accounts;
    private readonly IClassSections sections;

    [ObservableProperty] private string gmail = "";
    [ObservableProperty] private string teacherIdNumber = "";
    [ObservableProperty] private string firstName = "";
    [ObservableProperty] private string middleName = "";
    [ObservableProperty] private string lastName = "";
    [ObservableProperty] private string password = "";
    [ObservableProperty] private string confirmPassword = "";

    [ObservableProperty] private string? gmailError;
    [ObservableProperty] private string? teacherIdNumberError;
    [ObservableProperty] private string? firstNameError;
    [ObservableProperty] private string? middleNameError;
    [ObservableProperty] private string? lastNameError;
    [ObservableProperty] private string? passwordError;
    [ObservableProperty] private string? confirmPasswordError;

    [ObservableProperty] private IReadOnlyList<ClassSectionDetails> classes = [];
    [ObservableProperty] private bool classesLoaded;
    [ObservableProperty] private bool addingClass;
    [ObservableProperty] private string sectionName = "";
    [ObservableProperty] private string subject = "";
    [ObservableProperty] private string gradeLevel = "";

    public bool HasDashboardAssessments => ActiveClass is not null && AssessmentsLoaded && HasAssessments;

    [RelayCommand]
    private void ShowRegistration()
    {
        Password = ConfirmPassword = "";
        ClearRegistrationErrors();
        Navigate(Screen.Register, "Create a teacher account");
    }

    [RelayCommand]
    private void ShowSignIn()
    {
        ClearRegistration();
        Navigate(Screen.SignIn, "Teacher sign-in");
    }

    [RelayCommand]
    private Task RegisterAsync() => RunAsync(async () =>
    {
        var identity = await accounts.RegisterAsync(new RegisterTeacher(
            Gmail, TeacherIdNumber, FirstName, MiddleName, LastName, Password, ConfirmPassword));
        ClearRegistration();
        Gmail = identity.Gmail;
        Navigate(Screen.SignIn, "Teacher sign-in");
        Notice = "Account created. Sign in with your Gmail and password.";
    });

    [RelayCommand]
    private Task SignInAsync() => RunAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(Gmail) || string.IsNullOrEmpty(Password))
            throw new TeacherRequestException("Enter your Gmail and password.");

        var identity = await accounts.SignInAsync(Gmail, Password);
        Password = "";
        if (identity is null)
            throw new TeacherRequestException("Gmail or password is incorrect.");

        Teacher = identity;
        Gmail = "";
        await LoadClassesAsync();
    });

    [RelayCommand]
    private void SignOut()
    {
        accounts.SignOut();
        Teacher = null;
        Classes = [];
        RubricList = [];
        ActiveRubric = null;
        RubricTitle = "";
        ClearClassDraft();
        ResetAssessmentWorkspace();
        ShowSignIn();
    }

    [RelayCommand]
    private Task OpenClassesAsync() => RunAsync(LoadClassesAsync);

    [RelayCommand]
    private Task OpenPreviewAsync() => RunAsync(async () =>
    {
        if (enterPreview is null) return;
        Teacher = await enterPreview();
        ClearRegistration();
        Gmail = "";
        await LoadClassesAsync();
    });

    private async Task LoadClassesAsync()
    {
        Navigate(Screen.Classes, $"Welcome back, {Teacher?.FirstName}!", "Select a class to manage its oral assessments.");
        ClassesLoaded = false;
        Classes = [];
        Classes = await sections.ListAsync();
        ClassesLoaded = true;
        if (IsPreview && ActiveClass is null)
            ActiveClass = Classes.FirstOrDefault();

        if (assessments is not null && ActiveClass is { } section)
        {
            if (!Classes.Any(item => item.Id == section.Id))
            {
                ActiveClass = null;
                ClearAssessmentSelection();
                AssessmentList = [];
                AssessmentsLoaded = false;
                return;
            }

            AssessmentsLoaded = false;
            AssessmentList = (await assessments.ListAsync(section.Id)).OrderBy(item => item.Deadline).ToArray();
            AssessmentsLoaded = true;
        }
    }

    [RelayCommand]
    private void AddClass()
    {
        if (!OnClasses)
            Navigate(Screen.Classes, $"Welcome back, {Teacher?.FirstName}!", "Select a class to manage its oral assessments.");
        AddingClass = true;
    }

    [RelayCommand]
    private void CancelClass() => ClearClassDraft();

    [RelayCommand]
    private Task SaveClassAsync() => RunAsync(async () =>
    {
        var section = await sections.CreateAsync(new CreateClassSection(SectionName, Subject, GradeLevel));
        ClearClassDraft();
        Classes = [.. Classes, section];
        ClassesLoaded = true;
        Notice = "Class created. Its ID and invite code are on the class card.";
        Classes = await sections.ListAsync();
    });

    [RelayCommand]
    private Task CopyInviteAsync(string? inviteCode) => RunAsync(async () =>
    {
        if (inviteCode is null) return;
        await copyText(inviteCode);
        Notice = "Invite code copied.";
    });

    private void ClearClassDraft()
    {
        SectionName = Subject = GradeLevel = "";
        AddingClass = false;
    }

    private void ClearRegistration()
    {
        Password = ConfirmPassword = TeacherIdNumber = FirstName = MiddleName = LastName = "";
        ClearRegistrationErrors();
    }

    private void ClearRegistrationErrors() =>
        GmailError = TeacherIdNumberError = FirstNameError = MiddleNameError = LastNameError =
            PasswordError = ConfirmPasswordError = null;

    private bool ShowRegistrationError(TeacherRequestException exception)
    {
        if (!OnRegistration) return false;

        switch (exception.Field)
        {
            case nameof(Gmail): GmailError = exception.Message; break;
            case nameof(TeacherIdNumber): TeacherIdNumberError = exception.Message; break;
            case nameof(FirstName): FirstNameError = exception.Message; break;
            case nameof(MiddleName): MiddleNameError = exception.Message; break;
            case nameof(LastName): LastNameError = exception.Message; break;
            case nameof(Password): PasswordError = exception.Message; break;
            case nameof(ConfirmPassword): ConfirmPasswordError = exception.Message; break;
            default: return false;
        }

        return true;
    }
}
