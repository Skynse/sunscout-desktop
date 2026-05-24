using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SunScout.Desktop.Services;

namespace SunScout.Desktop.ViewModels;

public partial class SettingsViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public SettingsViewModel(AppServices services)
    {
        _services = services;
        LoadFromConfig();
    }

    [ObservableProperty] private int _rtmpPort = 1935;
    [ObservableProperty] private string _rtmpApp = "live";
    [ObservableProperty] private string _rtmpStreamKey = string.Empty;
    [ObservableProperty] private string _classifierModelPath = "assets/models/best_model.onnx";
    [ObservableProperty] private string _detectorModelPath = "assets/models/best.onnx";
    [ObservableProperty] private string _dataDirectory = AppPaths.DataDirectory;
    [ObservableProperty] private float _detectorConfidence = 0.35f;
    [ObservableProperty] private float _detectorIou = 0.45f;
    [ObservableProperty] private bool _useDetectorBeforeClassify = true;
    [ObservableProperty] private bool _autoRunInspectionOnImport;
    [ObservableProperty] private bool _autoCapturePanelsOnLiveFeed = true;
    [ObservableProperty] private int _panelCaptureIntervalMs = 2500;
    [ObservableProperty] private float _panelCaptureDedupeIou = 0.55f;
    [ObservableProperty] private int _maxPanelsPerCapture = 12;
    [ObservableProperty] private bool _showLiveOverlays = true;
    [ObservableProperty] private int _liveOverlayIntervalMs = 400;
    [ObservableProperty] private string? _statusText;

    public string DecoderDescription =>
        "LiveStreamingServerNet RTMP ingest · FFmpeg decode · ONNX YOLO detection · ONNX EfficientNet classification";

    public void LoadFromConfig()
    {
        var cfg = _services.Config.Current;
        RtmpPort = cfg.RtmpPort;
        RtmpApp = cfg.RtmpApp;
        RtmpStreamKey = cfg.RtmpStreamKey;
        ClassifierModelPath = cfg.ClassifierModelPath;
        DetectorModelPath = cfg.DetectorModelPath;
        DataDirectory = cfg.DataDirectory;
        DetectorConfidence = cfg.DetectorConfidence;
        DetectorIou = cfg.DetectorIou;
        UseDetectorBeforeClassify = cfg.UseDetectorBeforeClassify;
        AutoRunInspectionOnImport = cfg.AutoRunInspectionOnImport;
        AutoCapturePanelsOnLiveFeed = cfg.AutoCapturePanelsOnLiveFeed;
        PanelCaptureIntervalMs = cfg.PanelCaptureIntervalMs;
        PanelCaptureDedupeIou = cfg.PanelCaptureDedupeIou;
        MaxPanelsPerCapture = cfg.MaxPanelsPerCapture;
        ShowLiveOverlays = cfg.ShowLiveOverlays;
        LiveOverlayIntervalMs = cfg.LiveOverlayIntervalMs;
    }

    [RelayCommand]
    private void SaveSettings()
    {
        _services.Config.Update(cfg =>
        {
            cfg.RtmpPort = RtmpPort is >= 1 and <= 65535 ? RtmpPort : 1935;
            cfg.RtmpApp = string.IsNullOrWhiteSpace(RtmpApp) ? "live" : RtmpApp.Trim();
            cfg.RtmpStreamKey = RtmpStreamKey.Trim();
            cfg.ClassifierModelPath = ClassifierModelPath.Trim();
            cfg.DetectorModelPath = DetectorModelPath.Trim();
            cfg.DataDirectory = DataDirectory.Trim();
            cfg.DetectorConfidence = Math.Clamp(DetectorConfidence, 0.05f, 0.95f);
            cfg.DetectorIou = Math.Clamp(DetectorIou, 0.05f, 0.95f);
            cfg.UseDetectorBeforeClassify = UseDetectorBeforeClassify;
            cfg.AutoRunInspectionOnImport = AutoRunInspectionOnImport;
            cfg.AutoCapturePanelsOnLiveFeed = AutoCapturePanelsOnLiveFeed;
            cfg.PanelCaptureIntervalMs = Math.Clamp(PanelCaptureIntervalMs, 500, 60000);
            cfg.PanelCaptureDedupeIou = Math.Clamp(PanelCaptureDedupeIou, 0.1f, 0.95f);
            cfg.MaxPanelsPerCapture = Math.Clamp(MaxPanelsPerCapture, 1, 100);
            cfg.ShowLiveOverlays = ShowLiveOverlays;
            cfg.LiveOverlayIntervalMs = Math.Clamp(LiveOverlayIntervalMs, 100, 5000);
        });

        AppPaths.Configure(_services.Config.Current);
        _services.Database.Initialize();
        StatusText = "Settings saved.";
    }

    [RelayCommand]
    private void ClearAllData()
    {
        _services.Database.ClearAllData();
        StatusText = "All local projects and images were deleted.";
    }
}
