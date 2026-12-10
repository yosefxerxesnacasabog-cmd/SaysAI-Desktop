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
}

public partial class CriteriaEditor : ViewModelBase
{
    public ObservableCollection<CriterionDraft> Rows { get; } = [new()];

    public IReadOnlyList<RubricCriterionInput> Read()
    {
        if (Rows.Count == 0)
            throw new TeacherRequestException("Add at least one criterion.");

        return Rows.Select((row, index) =>
        {
            int position = index + 1;
            if (string.IsNullOrWhiteSpace(row.Name) || row.Name.Trim().Length > 120)
                throw new TeacherRequestException($"Criterion {position} needs a name of up to 120 characters.");
            if (string.IsNullOrWhiteSpace(row.Description))
                throw new TeacherRequestException($"Enter a description for criterion {position}.");
            if (!decimal.TryParse(row.MaxPoints, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingWhite |
                    NumberStyles.AllowTrailingWhite, CultureInfo.CurrentCulture, out decimal points) ||
                points is <= 0 or > 99_999_999.99m || decimal.Round(points, 2) != points)
                throw new TeacherRequestException($"Enter positive points with up to two decimal places for criterion {position}.");

            return new RubricCriterionInput(row.Name.Trim(), row.Description.Trim(), points);
        }).ToArray();
    }

    [RelayCommand]
    private void AddCriterion() => Rows.Add(new CriterionDraft());

    [RelayCommand]
    private void RemoveCriterion(CriterionDraft? criterion)
    {
        if (criterion is not null)
            Rows.Remove(criterion);
    }
}
