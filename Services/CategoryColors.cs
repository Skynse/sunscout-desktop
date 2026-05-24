using SunScout.Desktop.Models;

namespace SunScout.Desktop.Services;

public static class CategoryColors
{
    private static readonly Dictionary<string, string> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Clean"] = "#4CAF50",
        ["Non-Defective"] = "#4CAF50",
        ["Bird-drop"] = "#FF9800",
        ["Dusty"] = "#FFC107",
        ["Electrical-damage"] = "#F44336",
        ["Electrical-Damage"] = "#F44336",
        ["Physical-Damage"] = "#E91E63",
        ["Snow-Covered"] = "#2196F3",
        ["Snow"] = "#2196F3",
        ["Defective"] = "#F44336",
    };

    public static string Get(string? label) =>
        label != null && Map.TryGetValue(label, out var color) ? color : "#6C8EBF";

    public static bool IsHealthy(string? label) =>
        label != null && (label.Equals("Clean", StringComparison.OrdinalIgnoreCase) ||
                          label.Equals("Non-Defective", StringComparison.OrdinalIgnoreCase));
}

public static class InsightService
{
    public static (string Status, string Summary, string Recommendations) BuildRunInsights(
        IReadOnlyList<DatasetAsset> assets)
    {
        var analyzed = assets.Where(a => a.HasPrediction).ToList();
        if (analyzed.Count == 0)
        {
            return ("pending", "No analyzed assets yet.", "Run inspection on project assets.");
        }

        var healthy = analyzed.Count(a => CategoryColors.IsHealthy(a.PredictedLabel));
        var defects = analyzed.Count - healthy;
        var breakdown = analyzed
            .GroupBy(a => a.PredictedLabel ?? "Unknown")
            .OrderByDescending(g => g.Count())
            .Select(g => $"{g.Key}: {g.Count()}")
            .ToList();

        var status = defects > 0 ? "action-required" : "clear";
        var summary =
            $"Analyzed {analyzed.Count} assets. Healthy: {healthy}, faults: {defects}. " +
            string.Join(", ", breakdown) + ".";

        var recommendations = defects > 0
            ? "Review flagged panels, validate labels, and export labeled data for retraining."
            : "Portfolio looks healthy. Continue collecting labeled drone imagery for model improvement.";

        return (status, summary, recommendations);
    }
}
