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

    [ObservableProperty, NotifyPropertyChangedFor(nameof(ClassCards)), NotifyPropertyChangedFor(nameof(ShowEmptyClasses))]
    private IReadOnlyList<ClassSectionDetails> classes = [];
    public IReadOnlyList<ClassCard> ClassCards => Classes.Select((section, index) => new ClassCard(section, index % 3)).ToArray();
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowEmptyClasses))] private bool classesLoaded;
    [ObservableProperty, NotifyPropertyChangedFor(nameof(CanUseWorkspace))] private bool addingClass;
    [ObservableProperty] private string sectionName = "";
    [ObservableProperty] private string subject = "";
    [ObservableProperty] private string gradeLevel = "";
    [ObservableProperty] private string? sectionNameError;
    [ObservableProperty] private string? subjectError;
    [ObservableProperty] private string? gradeLevelError;
    public bool ShowEmptyClasses => ClassesLoaded && Classes.Count == 0;
    public bool IsGrade7 => GradeLevel == "7";
    public bool IsGrade8 => GradeLevel == "8";
    public bool IsGrade9 => GradeLevel == "9";
    public bool IsGrade10 => GradeLevel == "10";

    [RelayCommand]
    private void SelectGrade(string grade) => GradeLevel = grade;

    partial void OnGradeLevelChanged(string value)
    {
        GradeLevelError = null;
        OnPropertyChanged(nameof(IsGrade7));
        OnPropertyChanged(nameof(IsGrade8));
        OnPropertyChanged(nameof(IsGrade9));
        OnPropertyChanged(nameof(IsGrade10));
    }

    partial void OnSectionNameChanged(string value) => SectionNameError = null;
    partial void OnSubjectChanged(string value) => SubjectError = null;
    partial void OnGmailChanged(string value) => GmailError = null;
    partial void OnTeacherIdNumberChanged(string value) => TeacherIdNumberError = null;
    partial void OnFirstNameChanged(string value) => FirstNameError = null;
    partial void OnMiddleNameChanged(string value) => MiddleNameError = null;
    partial void OnLastNameChanged(string value) => LastNameError = null;
    partial void OnPasswordChanged(string value)
    {
        PasswordError = null;
        ConfirmPasswordError = null;
    }
    partial void OnConfirmPasswordChanged(string value) => ConfirmPasswordError = null;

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
        GmailError = string.IsNullOrWhiteSpace(Gmail) ? "Enter your Gmail." : null;
        PasswordError = string.IsNullOrEmpty(Password) ? "Enter your password." : null;
        if (GmailError is not null || PasswordError is not null) return;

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
        ClearClassDraft();
        ClearAssessmentSelection();
        ActiveClass = null;
        AssessmentList = [];
        ClassStudents = [];
        PeopleSearch = "";
        PeopleSortIndex = 0;
        Navigate(Screen.Classes, "Home");
        ClassesLoaded = false;
        Classes = await sections.ListAsync();
        ClassesLoaded = true;
    }

    [RelayCommand]
    private void AddClass()
    {
        if (!OnClasses || !CanUseWorkspace) return;
        Error = null;
        Notice = null;
        AddingClass = true;
    }

    [RelayCommand]
    private void CancelClass()
    {
        if (!AddingClass || Busy) return;
        ClearClassDraft();
        Error = null;
    }

    [RelayCommand]
    private Task SaveClassAsync() => RunAsync(async () =>
    {
        if (!AddingClass || !OnClasses) return;
        SectionNameError = string.IsNullOrWhiteSpace(SectionName) ? "Enter a section name." : null;
        SubjectError = string.IsNullOrWhiteSpace(Subject) ? "Enter a subject." : null;
        GradeLevelError = GradeLevel is not ("7" or "8" or "9" or "10") ? "Select a grade level." : null;
        if (SectionNameError is not null || SubjectError is not null || GradeLevelError is not null) return;

        ClassSectionDetails section;
        try
        {
            section = await sections.CreateAsync(new CreateClassSection(SectionName, Subject, GradeLevel));
        }
        catch (TeacherRequestException exception) when (exception.Field is nameof(SectionName) or nameof(Subject) or nameof(GradeLevel))
        {
            switch (exception.Field)
            {
                case nameof(SectionName): SectionNameError = exception.Message; break;
                case nameof(Subject): SubjectError = exception.Message; break;
                case nameof(GradeLevel): GradeLevelError = exception.Message; break;
            }
            return;
        }
        ClearClassDraft();
        Classes = [.. Classes, section];
        ClassesLoaded = true;
        Notice = "Class created.";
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
        SectionNameError = SubjectError = GradeLevelError = null;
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

public sealed record ClassCard(ClassSectionDetails Section, int ColorIndex)
{
    public bool Alternate => ColorIndex == 1;
    public bool Deep => ColorIndex == 2;
}
