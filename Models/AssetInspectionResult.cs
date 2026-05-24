using SunScout.Desktop.Services;

namespace SunScout.Desktop.Models;

public sealed class AssetInspectionResult
{
    public required string PredictedLabel { get; init; }
    public float PredictedConfidence { get; init; }
    public IReadOnlyList<PanelDetectionResult> Panels { get; init; } = [];
    public ClassificationResult? WholeImageClassification { get; init; }
}

public sealed class PanelDetectionResult
{
    public required string DetectorClass { get; init; }
    public float DetectorConfidence { get; init; }
    public float X { get; init; }
    public float Y { get; init; }
    public float Width { get; init; }
    public float Height { get; init; }
    public string? FaultLabel { get; init; }
    public float? FaultConfidence { get; init; }
}
