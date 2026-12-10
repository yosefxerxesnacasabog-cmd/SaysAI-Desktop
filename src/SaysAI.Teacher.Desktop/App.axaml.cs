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
            ServiceProvider services = new ServiceCollection().AddTeacherData(postgres).BuildServiceProvider();
            Services = services;
            var window = new MainWindow();
            var development = desktop.Args?.Contains("--frontend-demo") == true
                ? new DevelopmentAssessments(services.GetRequiredService<TeacherSession>())
                : null;
            window.DataContext = new WorkspaceViewModel(
                services.GetRequiredService<ITeacherAccounts>(),
                services.GetRequiredService<IClassSections>(),
                services.GetRequiredService<IReusableRubrics>(),
                (IAssessmentDeletion?)development ?? services.GetRequiredService<IAssessmentDeletion>(),
                (IAssessments?)development ?? services.GetService<IAssessments>(),
                (IAssessmentResults?)development ?? services.GetService<IAssessmentResults>(),
                development is not null, !string.IsNullOrWhiteSpace(postgres),
                window.CopyTextAsync, window.PickMaterialsAsync);
            desktop.MainWindow = window;
            desktop.Exit += (_, _) => services.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
