namespace SunScout.Desktop.Models;

public static class DatasetDefaults
{
    public static IReadOnlyList<string> Labels { get; } =
    [
        "Clean",
        "Bird-drop",
        "Dusty",
        "Electrical-damage",
        "Physical-Damage",
        "Snow-Covered",
    ];
}

public sealed class Dataset
{
    public long Id { get; init; }
    public required string Name { get; init; }
    public string Description { get; init; } = string.Empty;
    public string SourceType { get; init; } = "mixed";
    public IReadOnlyList<string> Labels { get; init; } = DatasetDefaults.Labels;
    public int AssetCount { get; init; }
    public int LabeledCount { get; init; }
    public int AnalyzedCount { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}

public sealed class DatasetAsset
{
    public long Id { get; init; }
    public long DatasetId { get; init; }
    public required string FilePath { get; init; }
    public required string OriginalName { get; init; }
    public string SourceType { get; init; } = "mixed";
    public string UserLabel { get; init; } = string.Empty;
    public string Notes { get; init; } = string.Empty;
    public string AnalysisStatus { get; init; } = "pending";
    public string? PredictedLabel { get; init; }
    public double? PredictedConfidence { get; init; }
    public int PanelCount { get; init; }
    public DateTimeOffset CreatedAt { get; init; }

    public bool IsLabeled => !string.IsNullOrWhiteSpace(UserLabel);
    public bool HasPrediction => !string.IsNullOrWhiteSpace(PredictedLabel);
    public bool LabelMatchesPrediction =>
        HasPrediction && IsLabeled &&
        string.Equals(UserLabel, PredictedLabel, StringComparison.OrdinalIgnoreCase);
}

public sealed class DatasetRun
{
    public long Id { get; init; }
    public long DatasetId { get; init; }
    public string Status { get; init; } = "complete";
    public int AssetCount { get; init; }
    public int DefectCount { get; init; }
    public int HealthyCount { get; init; }
    public string Summary { get; init; } = string.Empty;
    public string Recommendations { get; init; } = string.Empty;
    public DateTimeOffset CreatedAt { get; init; }
}

public sealed class PanelDetection
{
    public long Id { get; init; }
    public long AssetId { get; init; }
    public string DetectorClass { get; init; } = string.Empty;
    public float DetectorConfidence { get; init; }
    public float X { get; init; }
    public float Y { get; init; }
    public float Width { get; init; }
    public float Height { get; init; }
    public string? FaultLabel { get; init; }
    public float? FaultConfidence { get; init; }
}

public sealed class PortfolioStats
{
    public int ProjectCount { get; init; }
    public int AssetCount { get; init; }
    public int LabeledCount { get; init; }
    public int AnalyzedCount { get; init; }
    public int FaultCount { get; init; }
}
