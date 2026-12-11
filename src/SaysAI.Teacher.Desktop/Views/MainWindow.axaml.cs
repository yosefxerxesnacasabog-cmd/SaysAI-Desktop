using System;
using System.IO;
using System.ComponentModel;
using System.Text;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using SaysAI.Teacher.Application;
using SaysAI.Teacher.Desktop.ViewModels;

namespace SaysAI.Teacher.Desktop.Views;

public partial class MainWindow : Window
{
    private static readonly TimeSpan ToastDuration = TimeSpan.FromSeconds(3);
    private readonly DispatcherTimer toastTimer = new() { Interval = ToastDuration };
    private WorkspaceViewModel? workspace;

    public static readonly StyledProperty<int> ClassCardColumnsProperty =
        AvaloniaProperty.Register<MainWindow, int>(nameof(ClassCardColumns), 3);

    public int ClassCardColumns
    {
        get => GetValue(ClassCardColumnsProperty);
        set => SetValue(ClassCardColumnsProperty, value);
    }

    public MainWindow()
    {
        InitializeComponent();
        toastTimer.Tick += (_, _) =>
        {
            toastTimer.Stop();
            if (workspace is not { } current) return;
            current.Notice = null;
            if (!current.AddingClass)
                current.Error = null;
        };
        DataContextChanged += (_, _) =>
        {
            DetachWorkspace();
            workspace = DataContext as WorkspaceViewModel;
            if (workspace is { } current)
                current.PropertyChanged += OnWorkspaceChanged;
        };
        Closed += (_, _) => DetachWorkspace();
    }

    private void DetachWorkspace()
    {
        toastTimer.Stop();
        if (workspace is { } current)
            current.PropertyChanged -= OnWorkspaceChanged;
        workspace = null;
    }

    private void OnWorkspaceChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(WorkspaceViewModel.Heading))
            Dispatcher.UIThread.Post(PageScroll.ScrollToHome, DispatcherPriority.Loaded);
        if (args.PropertyName == nameof(WorkspaceViewModel.AddingClass))
        {
            toastTimer.Stop();
            Dispatcher.UIThread.Post(() =>
            {
                if (workspace is { AddingClass: true })
                    ClassSectionNameField.Focus();
                else if (workspace is { OnClasses: true })
                    AddClassButton.Focus();
            }, DispatcherPriority.Loaded);
        }
        if (args.PropertyName == nameof(WorkspaceViewModel.DeletePreview) && workspace?.DeletePreview is not null)
            Dispatcher.UIThread.Post(() => CancelDeletionButton.Focus(), DispatcherPriority.Loaded);
        if (args.PropertyName == nameof(WorkspaceViewModel.Busy) && workspace is { Busy: false, DeletePreview: not null })
            Dispatcher.UIThread.Post(() => CancelDeletionButton.Focus(), DispatcherPriority.Loaded);
        if (args.PropertyName is nameof(WorkspaceViewModel.Notice) or nameof(WorkspaceViewModel.Error))
        {
            toastTimer.Stop();
            if (workspace is { AddingClass: false } current && (current.Notice is not null || current.Error is not null))
                toastTimer.Start();
        }
    }

    private void ResizeClassGrid(object? sender, SizeChangedEventArgs args) =>
        ClassCardColumns = Math.Clamp((int)((args.NewSize.Width - 40) / 264), 1, 3);

    internal async Task OpenMaterialAsync(LearningMaterialInput material)
    {
        var fileName = Path.GetFileName(material.FileName);
        if (string.IsNullOrWhiteSpace(fileName) || !AssessmentLimits.IsSupportedMaterial(fileName) ||
            fileName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new TeacherRequestException("This reference material cannot be opened.");
        try
        {
            var folder = Path.Combine(Path.GetTempPath(), "SaysAI", "Reference Materials", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, fileName);
            await File.WriteAllBytesAsync(path, material.Content);
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new TeacherRequestException("SaysAI could not prepare the reference material to open.");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new TeacherRequestException("Windows could not open this reference material. Check that a default app is installed for this file type.");
        }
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
