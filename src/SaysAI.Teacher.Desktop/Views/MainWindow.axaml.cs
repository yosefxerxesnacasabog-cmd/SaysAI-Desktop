using System;
using System.IO;
using System.Text;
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

    internal async Task<string?> PickEvidenceAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose assessment evidence",
            FileTypeFilter = [new FilePickerFileType("JSON evidence") { Patterns = ["*.json"] }]
        });
        if (files.Count == 0) return null;

        using var file = files[0];
        try
        {
            await using var stream = await file.OpenReadAsync();
            using var content = new MemoryStream();
            var buffer = new byte[64 * 1024];
            const int limit = EvidenceIntakeRules.MaximumJsonBytes;
            int read;
            while ((read = await stream.ReadAsync(buffer.AsMemory(
                0, Math.Min(buffer.Length, limit - (int)content.Length + 1)))) != 0)
            {
                if (read > limit - content.Length)
                    throw new TeacherRequestException("Choose a JSON evidence file of 10 MiB or less.");
                content.Write(buffer, 0, read);
            }

            var json = new UTF8Encoding(false, true).GetString(content.GetBuffer(), 0, (int)content.Length);
            return json.TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            throw new TeacherRequestException("The evidence file must contain valid UTF-8 text.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new TeacherRequestException("The evidence file could not be read. Check access and try again.");
        }
    }
}
