using Avalonia.Controls;
using SaysAI.Teacher.Desktop.ViewModels;

namespace SaysAI.Teacher.Desktop.Views;

public partial class AssessmentResultView : UserControl
{
    private WorkspaceViewModel? workspace;

    public AssessmentResultView()
    {
        InitializeComponent();
        SizeChanged += (_, args) => ArrangeEvidence(args.NewSize.Width);
        DataContextChanged += (_, _) =>
        {
            if (workspace is not null)
                workspace.PropertyChanged -= UpdateEvidence;
            workspace = DataContext as WorkspaceViewModel;
            if (workspace is not null)
                workspace.PropertyChanged += UpdateEvidence;
            ArrangeEvidence(Bounds.Width);
        };
    }

    private void UpdateEvidence(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(WorkspaceViewModel.HasAttempt))
            ArrangeEvidence(Bounds.Width);
    }

    private void ArrangeEvidence(double width)
    {
        bool sideBySide = width >= 730 && workspace?.HasAttempt == true;
        ResultColumns.ColumnDefinitions[1].Width = sideBySide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetColumnSpan(ResultTabsPanel, sideBySide ? 1 : 2);
        Grid.SetColumn(ResultEvidence, sideBySide ? 1 : 0);
        Grid.SetColumnSpan(ResultEvidence, sideBySide ? 1 : 2);
        Grid.SetRow(ResultEvidence, sideBySide ? 0 : 1);
    }
}
