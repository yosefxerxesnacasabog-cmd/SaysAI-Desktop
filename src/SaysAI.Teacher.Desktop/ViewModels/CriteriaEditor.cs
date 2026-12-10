using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Desktop.ViewModels;

public partial class CriterionDraft : ViewModelBase
{
    [ObservableProperty] private string name = "";
    [ObservableProperty] private string description = "";
    [ObservableProperty] private string maxPoints = "";
    [ObservableProperty] private string? nameError;
    [ObservableProperty] private string? descriptionError;
    [ObservableProperty] private string? pointsError;

    partial void OnNameChanged(string value) => NameError = null;
    partial void OnDescriptionChanged(string value) => DescriptionError = null;
    partial void OnMaxPointsChanged(string value) => PointsError = null;

    internal bool TryReadPoints(out decimal points) =>
        decimal.TryParse(MaxPoints, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite |
            NumberStyles.AllowTrailingWhite, CultureInfo.CurrentCulture, out points)
        && points is > 0 and <= 99_999_999.99m && decimal.Round(points, 2) == points;
}

public partial class CriteriaEditor : ViewModelBase
{
    public ObservableCollection<CriterionDraft> Rows { get; } = [new()];
    [ObservableProperty] private string? error;
    public decimal TotalPoints => Rows.Sum(row => row.TryReadPoints(out decimal value) ? value : 0m);

    public CriteriaEditor()
    {
        Rows[0].PropertyChanged += RefreshTotal;
    }

    private void RefreshTotal(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(CriterionDraft.MaxPoints))
            OnPropertyChanged(nameof(TotalPoints));
    }

    public IReadOnlyList<RubricCriterionInput>? Validate()
    {
        Error = Rows.Count == 0 ? "Add at least one criterion." : null;
        var criteria = new List<RubricCriterionInput>(Rows.Count);
        foreach (var row in Rows)
        {
            row.NameError = string.IsNullOrWhiteSpace(row.Name) || row.Name.Trim().Length > 120
                ? "Enter a name of up to 120 characters." : null;
            row.DescriptionError = string.IsNullOrWhiteSpace(row.Description) ? "Description is required." : null;
            bool validPoints = row.TryReadPoints(out decimal points);
            row.PointsError = validPoints ? null : "Use positive points with up to two decimal places.";
            if (row.NameError is null && row.DescriptionError is null && row.PointsError is null)
                criteria.Add(new RubricCriterionInput(row.Name.Trim(), row.Description.Trim(), points));
        }

        return Error is null && criteria.Count == Rows.Count ? criteria : null;
    }

    [RelayCommand]
    private void AddCriterion()
    {
        Error = null;
        var row = new CriterionDraft();
        row.PropertyChanged += RefreshTotal;
        Rows.Add(row);
        OnPropertyChanged(nameof(TotalPoints));
    }

    [RelayCommand]
    private void RemoveCriterion(CriterionDraft? criterion)
    {
        if (criterion is not null && Rows.Remove(criterion))
        {
            criterion.PropertyChanged -= RefreshTotal;
            OnPropertyChanged(nameof(TotalPoints));
        }
    }
}
