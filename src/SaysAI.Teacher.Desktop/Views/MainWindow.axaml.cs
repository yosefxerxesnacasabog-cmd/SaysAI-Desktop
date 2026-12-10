using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SaysAI.Teacher.Application;
using SaysAI.Teacher.Desktop.ViewModels;

namespace SaysAI.Teacher.Desktop.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is WorkspaceViewModel workspace)
                workspace.PropertyChanged += (_, args) =>
                {
                    if (args.PropertyName == nameof(WorkspaceViewModel.Heading))
                        Dispatcher.UIThread.Post(PageScroll.ScrollToHome, DispatcherPriority.Loaded);
                };
        };
    }

    private async void PickClass(object? sender, RoutedEventArgs args)
    {
        if (DataContext is WorkspaceViewModel { Busy: false } workspace &&
            sender is Button { DataContext: ClassSectionDetails section })
        {
            ClassMenu.Flyout?.Hide();
            await workspace.OpenClassCommand.ExecuteAsync(section);
        }
    }

    private async void OpenParticipation(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceViewModel { Busy: false, ActiveAssessment: not null } workspace)
            return;
        if (!workspace.OnAssessment)
            await workspace.BackToAssessmentCommand.ExecuteAsync(null);

        Dispatcher.UIThread.Post(() => ParticipationHeading.BringIntoView(), DispatcherPriority.Loaded);
    }

    internal async Task CopyTextAsync(string text)
    {
        if (Clipboard is not { } clipboard)
            throw new TeacherRequestException("The clipboard is unavailable. Select the invite code and copy it manually.");

        await clipboard.SetTextAsync(text);
    }

    internal async Task<LearningMaterialInput[]> PickMaterialsAsync(long attachedBytes)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose learning materials",
            AllowMultiple = true
        });
        try
        {
            return await LearningMaterialFiles.ReadAsync(files, attachedBytes);
        }
        finally
        {
            foreach (var file in files)
                file.Dispose();
        }
    }
}
