using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using SaysAI.Teacher.Application;

namespace SaysAI.Teacher.Desktop.ViewModels;

public partial class RubricScoreRow : ObservableObject
{
    public RubricScoreRow(RubricResult result, decimal? initialScore)
    {
        CriterionId = result.CriterionId;
        Criterion = result.Criterion;
        Evidence = result.Evidence;
        MaxPoints = result.MaxPoints;
        OriginalAiScore = result.AvailableSuggestedPoints?.ToString("0.##", CultureInfo.CurrentCulture) ?? "—";
        score = initialScore?.ToString("G29", CultureInfo.CurrentCulture) ?? "";
    }

    public Guid? CriterionId { get; }
    public string Criterion { get; }
    public string? Evidence { get; }
    public decimal MaxPoints { get; }
    public string OriginalAiScore { get; }

    [ObservableProperty] private string score;

    public decimal? ValidScore =>
        decimal.TryParse(Score, NumberStyles.Number, CultureInfo.CurrentCulture, out decimal value) &&
        AssessmentLimits.IsStoredPoints(value) && value <= MaxPoints ? value : null;
}
