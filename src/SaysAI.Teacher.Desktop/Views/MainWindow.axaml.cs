using System;
using System.Collections.Generic;
using System.IO;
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

    internal async Task<LearningMaterialInput[]> PickMaterialsAsync()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose learning materials",
            AllowMultiple = true
        });
        var materials = new List<LearningMaterialInput>();
        foreach (var file in files)
        {
            try
            {
                await using var stream = await file.OpenReadAsync();
                using var content = new MemoryStream();
                await stream.CopyToAsync(content);
                materials.Add(new LearningMaterialInput(file.Name, MediaType(file.Name), content.ToArray()));
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new TeacherRequestException($"Could not read {file.Name}. Check access and choose the file again.");
            }
        }

        return materials.ToArray();
    }

    private static string MediaType(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".pdf" => "application/pdf",
        ".txt" => "text/plain",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        _ => "application/octet-stream"
    };
}
