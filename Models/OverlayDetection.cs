namespace SunScout.Desktop.Models;

/// <summary>Detection box in normalized frame coordinates (0–1).</summary>
public sealed class OverlayDetection
{
    public required float X { get; init; }
    public required float Y { get; init; }
    public required float Width { get; init; }
    public required float Height { get; init; }
    public required string Label { get; init; }
    public required string Color { get; init; }
}
