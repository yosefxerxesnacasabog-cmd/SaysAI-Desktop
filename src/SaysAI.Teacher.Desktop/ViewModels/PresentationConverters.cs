using Avalonia.Data.Converters;
using Avalonia.Layout;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Desktop.ViewModels;

public static class PresentationConverters
{
    public static IMultiValueConverter IsActiveClass { get; } =
        new FuncMultiValueConverter<object, bool>(values =>
            values is [true, ClassSectionDetails selected, ClassSectionDetails candidate] && selected.Id == candidate.Id);

    public static IValueConverter ManilaDate { get; } =
        new FuncValueConverter<System.DateTimeOffset, string>(WorkspaceViewModel.FormatManila);
    public static IValueConverter Initials { get; } =
        new FuncValueConverter<string, string>(name => WorkspaceViewModel.Initials(name ?? ""));

    public static IValueConverter IsPending { get; } =
        new FuncValueConverter<AttemptStatus, bool>(status => status != AttemptStatus.Submitted);

    public static IValueConverter ReviewStatus { get; } =
        new FuncValueConverter<StudentAssessmentRow, string>(row => row switch
        {
            { Status: AttemptStatus.Submitted, Reviewed: true } => "Reviewed",
            { Status: AttemptStatus.Submitted } => "Needs review",
            { Status: AttemptStatus.InProgress } => "Awaiting submission",
            { Status: AttemptStatus.NotAttempted } => "Not started",
            _ => "Unavailable"
        });

    public static IValueConverter NeedsReview { get; } =
        new FuncValueConverter<StudentAssessmentRow, bool>(row =>
            row is { Status: AttemptStatus.Submitted, Reviewed: false });

    public static IValueConverter IsPrompt { get; } =
        new FuncValueConverter<TranscriptSpeaker, bool>(speaker => speaker == TranscriptSpeaker.Prompt);

    public static IValueConverter ConversationAlignment { get; } =
        new FuncValueConverter<TranscriptSpeaker, HorizontalAlignment>(speaker =>
            speaker == TranscriptSpeaker.Prompt ? HorizontalAlignment.Left : HorizontalAlignment.Right);

    public static IValueConverter IsStudent { get; } =
        new FuncValueConverter<TranscriptSpeaker, bool>(speaker => speaker == TranscriptSpeaker.Student);

    public static IValueConverter HasItems { get; } =
        new FuncValueConverter<int, bool>(count => count > 0);
}
