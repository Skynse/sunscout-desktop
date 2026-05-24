namespace SunScout.Desktop.Models;

public sealed class ClassificationResult
{
    public required string Category { get; init; }
    public required float Confidence { get; init; }
    public required IReadOnlyList<(string Label, float Score)> AllScores { get; init; }

    public string ConfidenceText => $"{Confidence * 100f:F1}%";
}
