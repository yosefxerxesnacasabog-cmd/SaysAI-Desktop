using System;
using System.Linq;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using SaysAI.Teacher.Application;
using SaysAI.Teacher.Data;
using SaysAI.Teacher.Desktop.ViewModels;
using SaysAI.Teacher.Desktop.Views;

namespace SaysAI.Teacher.Desktop;

public partial class App : Avalonia.Application
{
    public IServiceProvider Services { get; private set; } = null!;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            string? postgres = Environment.GetEnvironmentVariable(TeacherDataServices.ConnectionStringVariable);
            var preview = desktop.Args?.Contains("--preview") == true ? new PreviewTeacherData() : null;
            var registrations = new ServiceCollection();
            if (preview is null)
            {
                registrations.AddTeacherData(postgres);
            }
            else
            {
                registrations.AddSingleton<ITeacherAccounts>(preview);
                registrations.AddSingleton<IClassSections>(preview);
                registrations.AddSingleton<IReusableRubrics>(preview);
            }
            ServiceProvider services = registrations.BuildServiceProvider();
            Services = services;
            var window = new MainWindow();
            var development = preview?.Assessments ?? (desktop.Args?.Contains("--frontend-demo") == true
                ? new DevelopmentAssessments(services.GetRequiredService<TeacherSession>())
                : null);
            var workspace = new WorkspaceViewModel(
                services.GetRequiredService<ITeacherAccounts>(),
                services.GetRequiredService<IClassSections>(),
                services.GetRequiredService<IReusableRubrics>(),
                (IAssessmentDeletion?)development ?? services.GetRequiredService<IAssessmentDeletion>(),
                (IAssessments?)development ?? services.GetService<IAssessments>(),
                (IAssessmentResults?)development ?? services.GetService<IAssessmentResults>(),
                preview is null && development is not null, !string.IsNullOrWhiteSpace(postgres),
                window.CopyTextAsync, window.PickMaterialsAsync, preview is null ? null : preview.EnterAsync,
                development is null ? services.GetService<IAssessmentDetails>() : null,
                development is null ? services.GetService<IAssessmentEvidenceImport>() : null,
                window.PickEvidenceAsync, window.OpenMaterialAsync,
                development is null ? services.GetService<IClassEnrollments>() : null,
                development is null ? services.GetService<IAssessmentMaterials>() : null,
                development is null ? services.GetService<IAssessmentRosterQueries>() : null);
            window.DataContext = workspace;
            if (preview is not null)
                window.Opened += async (_, _) => await workspace.OpenPreviewCommand.ExecuteAsync(null);
            desktop.MainWindow = window;
            desktop.Exit += (_, _) => services.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
