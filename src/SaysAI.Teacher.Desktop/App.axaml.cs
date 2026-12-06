using System;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Microsoft.Extensions.DependencyInjection;
using SaysAI.Teacher.Data;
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
            desktop.MainWindow = new MainWindow();
            desktop.Exit += (_, _) => services.Dispose();
        }

        base.OnFrameworkInitializationCompleted();
    }
}
