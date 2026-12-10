using Avalonia.Data.Converters;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Desktop.ViewModels;

public static class PresentationConverters
{
    public static IValueConverter Initials { get; } =
        new FuncValueConverter<string, string>(name => WorkspaceViewModel.Initials(name ?? ""));

    public static IValueConverter IsPending { get; } =
        new FuncValueConverter<AttemptStatus, bool>(status => status != AttemptStatus.Submitted);

    public static IValueConverter IsPrompt { get; } =
        new FuncValueConverter<TranscriptSpeaker, bool>(speaker => speaker == TranscriptSpeaker.Prompt);

    public static IValueConverter SpeakerLabel { get; } =
        new FuncValueConverter<TranscriptSpeaker, string>(speaker => speaker == TranscriptSpeaker.Prompt ? "AI" : "ST");

    public static IValueConverter HasItems { get; } =
        new FuncValueConverter<int, bool>(count => count > 0);
}
