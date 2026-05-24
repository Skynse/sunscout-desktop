namespace SunScout.Desktop.Models;

public sealed class AppConfig
{
    public string DataDirectory { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SunScout");

    public string ClassifierModelPath { get; set; } = "assets/models/best_model.onnx";
    public string DetectorModelPath { get; set; } = "assets/models/best.onnx";

    public int RtmpPort { get; set; } = 1935;
    public string RtmpApp { get; set; } = "live";
    public string RtmpStreamKey { get; set; } = string.Empty;

    public float DetectorConfidence { get; set; } = 0.35f;
    public float DetectorIou { get; set; } = 0.45f;
    public bool UseDetectorBeforeClassify { get; set; } = true;
    public bool AutoRunInspectionOnImport { get; set; } = false;

    /// <summary>When streaming, run YOLO on frames and save detected panel crops to the selected project.</summary>
    public bool AutoCapturePanelsOnLiveFeed { get; set; } = true;

    /// <summary>Minimum milliseconds between live panel capture scans.</summary>
    public int PanelCaptureIntervalMs { get; set; } = 2500;

    /// <summary>Skip saving a panel if it overlaps a recently saved box above this IoU.</summary>
    public float PanelCaptureDedupeIou { get; set; } = 0.55f;

    /// <summary>Maximum panel crops saved per live capture scan (top confidence first).</summary>
    public int MaxPanelsPerCapture { get; set; } = 12;

    /// <summary>Draw YOLO boxes on the live feed preview.</summary>
    public bool ShowLiveOverlays { get; set; } = true;

    /// <summary>Milliseconds between live overlay detection passes.</summary>
    public int LiveOverlayIntervalMs { get; set; } = 400;
}
