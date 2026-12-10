using System;
using System.IO;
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

    private void ResizeClassGrid(object? sender, SizeChangedEventArgs args) =>
        ClassCardColumns = Math.Clamp((int)((args.NewSize.Width - 50) / 245), 1, 3);

    internal async Task SaveMaterialAsync(LearningMaterialInput material)
    {
        using var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Save and open reference material",
            SuggestedFileName = material.FileName
        });
        if (file is null) return;
        try
        {
            await using var stream = await file.OpenWriteAsync();
            await stream.WriteAsync(material.Content);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new TeacherRequestException("Could not save the reference material. Choose another location.");
        }
        var path = file.TryGetLocalPath();
        if (path is null || !string.Equals(Path.GetExtension(path), Path.GetExtension(material.FileName), StringComparison.OrdinalIgnoreCase))
            throw new TeacherRequestException("The reference material was saved. Open it from its saved location.");
        try
        {
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            throw new TeacherRequestException("The reference material was saved. Windows could not open it with a default app.");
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
