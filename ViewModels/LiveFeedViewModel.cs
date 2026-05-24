using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SunScout.Desktop.Models;
using SunScout.Desktop.Services;
using System.Collections.ObjectModel;

namespace SunScout.Desktop.ViewModels;

public partial class LiveFeedViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices _services;
    private readonly AnalysisViewModel _analysis;
    private readonly SettingsViewModel _settings;
    private FfmpegRtmpReceiver? _receiver;

    public event Action<long, IReadOnlyList<long>>? PanelsCaptured;

    public LiveFeedViewModel(AppServices services, AnalysisViewModel analysis, SettingsViewModel settings)
    {
        _services = services;
        _analysis = analysis;
        _settings = settings;
        RefreshProjects();
        UpdatePublishUrl();
        AutoCapturePanels = _services.Config.Current.AutoCapturePanelsOnLiveFeed;
        PanelCaptureIntervalMs = _services.Config.Current.PanelCaptureIntervalMs;
        ShowLiveOverlays = _services.Config.Current.ShowLiveOverlays;
    }

    [ObservableProperty] private bool _serverRunning;
    [ObservableProperty] private bool _listening;
    [ObservableProperty] private bool _streaming;
    [ObservableProperty] private WriteableBitmap? _videoFrame;
    [ObservableProperty] private bool _hasVideo;
    [ObservableProperty] private string _statusText = "RTMP server is stopped";
    [ObservableProperty] private string _publishUrl = "rtmp://127.0.0.1:1935/live";
    [ObservableProperty] private string _djiHint = "DJI Fly/Pilot: Server URL = publish URL above. Stream Key = leave blank.";
    [ObservableProperty] private int _frameCount;
    [ObservableProperty] private double _fps;
    [ObservableProperty] private string _resolution = "--";
    [ObservableProperty] private string? _errorText;
    [ObservableProperty] private string? _lastClassification;
    [ObservableProperty] private ObservableCollection<ProjectItemViewModel> _projects = [];
    [ObservableProperty] private ProjectItemViewModel? _captureProject;
    [ObservableProperty] private bool _autoCapturePanels = true;
    [ObservableProperty] private int _panelCaptureIntervalMs = 2500;
    [ObservableProperty] private int _panelsCapturedSession;
    [ObservableProperty] private string? _captureStatusText;
    [ObservableProperty] private bool _showLiveOverlays = true;
    [ObservableProperty] private ObservableCollection<OverlayDetection> _liveDetections = [];

    public bool HasCaptureProject => CaptureProject != null;
    public bool HasLiveDetections => LiveDetections.Count > 0;
    public string LiveDetectionSummary =>
        LiveDetections.Count > 0 ? $"{LiveDetections.Count} panel(s) detected" : string.Empty;

    public string WaitingMessage =>
        ServerRunning
            ? $"Listening on port {_settings.RtmpPort}.\n{DjiHint}\nffmpeg test: rtmp://127.0.0.1:{_settings.RtmpPort}/{_settings.RtmpApp}"
            : "Start the RTMP server, then push from ffmpeg or your DJI drone.";

    partial void OnCaptureProjectChanged(ProjectItemViewModel? value) =>
        OnPropertyChanged(nameof(HasCaptureProject));

    partial void OnAutoCapturePanelsChanged(bool value)
    {
        _services.Config.Update(cfg => cfg.AutoCapturePanelsOnLiveFeed = value);
        if (!value)
        {
            CaptureStatusText = null;
        }
    }

    partial void OnPanelCaptureIntervalMsChanged(int value)
    {
        var clamped = Math.Clamp(value, 500, 60000);
        if (clamped != value)
        {
            PanelCaptureIntervalMs = clamped;
            return;
        }

        _services.Config.Update(cfg => cfg.PanelCaptureIntervalMs = clamped);
    }

    partial void OnShowLiveOverlaysChanged(bool value)
    {
        _services.Config.Update(cfg => cfg.ShowLiveOverlays = value);
        if (!value)
        {
            LiveDetections = [];
            OnPropertyChanged(nameof(HasLiveDetections));
        }
    }

    partial void OnLiveDetectionsChanged(ObservableCollection<OverlayDetection> value)
    {
        OnPropertyChanged(nameof(HasLiveDetections));
        OnPropertyChanged(nameof(LiveDetectionSummary));
    }

    public void RefreshProjects()
    {
        Projects = new ObservableCollection<ProjectItemViewModel>(
            _services.Database.GetDatasets().Select(d => new ProjectItemViewModel(d)));
        CaptureProject ??= Projects.FirstOrDefault();
    }

    public void UpdatePublishUrl()
    {
        var ip = NetworkInfo.GetPrimaryLocalIp();
        PublishUrl = RtmpEndpoints.BuildPublishUrl(
            ip, _settings.RtmpPort, _settings.RtmpApp, _settings.RtmpStreamKey);
        DjiHint = string.IsNullOrWhiteSpace(_settings.RtmpStreamKey)
            ? "DJI Fly/Pilot: Server URL = publish URL above. Stream Key = leave blank."
            : $"DJI: Server URL = rtmp://{ip}:{_settings.RtmpPort}/{_settings.RtmpApp}  Stream Key = {_settings.RtmpStreamKey}";
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private void StartServer()
    {
        if (_settings.RtmpPort is < 1 or > 65535)
        {
            ErrorText = "RTMP port must be between 1 and 65535.";
            return;
        }

        ErrorText = null;
        UpdatePublishUrl();
        _services.LivePanelCapture.ResetSession();
        PanelsCapturedSession = 0;
        CaptureStatusText = null;
        LiveDetections = [];
        OnPropertyChanged(nameof(HasLiveDetections));
        _receiver = new FfmpegRtmpReceiver(1280, 720);
        _receiver.FrameReady += OnFrameReady;
        _receiver.StatsUpdated += OnStatsUpdated;
        _receiver.Start(_settings.RtmpPort, _settings.RtmpApp, _settings.RtmpStreamKey);
        ServerRunning = true;
        Listening = true;
        Streaming = false;
        StatusText = "Listening for publisher...";
        StartServerCommand.NotifyCanExecuteChanged();
        StopServerCommand.NotifyCanExecuteChanged();
        CaptureFrameCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(WaitingMessage));
    }

    private bool CanStart() => !ServerRunning;

    [RelayCommand(CanExecute = nameof(CanStop))]
    private void StopServer()
    {
        _receiver?.Dispose();
        _receiver = null;
        _services.LivePanelCapture.ResetSession();
        _captureInProgress = 0;
        _overlayInProgress = 0;
        LiveDetections = [];
        OnPropertyChanged(nameof(HasLiveDetections));
        ServerRunning = false;
        Listening = false;
        Streaming = false;
        VideoFrame = null;
        HasVideo = false;
        Fps = 0;
        Resolution = "--";
        StatusText = "RTMP server is stopped";
        StartServerCommand.NotifyCanExecuteChanged();
        StopServerCommand.NotifyCanExecuteChanged();
        CaptureFrameCommand.NotifyCanExecuteChanged();
        OnPropertyChanged(nameof(WaitingMessage));
    }

    private bool CanStop() => ServerRunning;

    [RelayCommand(CanExecute = nameof(CanClassifyFrame))]
    private async Task ClassifyCurrentFrameAsync()
    {
        if (VideoFrame == null)
        {
            return;
        }

        try
        {
            _services.LoadModels();
            var result = await Task.Run(() => _services.Pipeline.InspectBitmap(VideoFrame));
            UpdateLiveDetectionsFromResult(result, VideoFrame.PixelSize.Width, VideoFrame.PixelSize.Height);
            var panelText = result.Panels.Count > 0 ? $" · {result.Panels.Count} panels" : string.Empty;
            LastClassification = $"{result.PredictedLabel} ({result.PredictedConfidence * 100:F1}%){panelText}";
        }
        catch (Exception ex)
        {
            ErrorText = ex.Message;
        }
    }

    [RelayCommand(CanExecute = nameof(CanCaptureFrame))]
    private async Task CaptureFrameAsync()
    {
        if (VideoFrame == null || CaptureProject == null)
        {
            return;
        }

        try
        {
            using var ms = new MemoryStream();
            VideoFrame.Save(ms);
            var stored = _services.Images.SaveAssetImage(ms.ToArray(), ".png");
            var assetId = _services.Database.InsertAsset(
                CaptureProject.Id,
                stored,
                $"live_{DateTime.Now:yyyyMMdd_HHmmss}.png",
                "rtmp");

            if (_services.Config.Current.AutoRunInspectionOnImport)
            {
                _services.InspectionQueue.Enqueue(assetId);
            }

            _analysis.NotifyExternalUpdate();
            LastClassification = $"Saved frame to project {CaptureProject.Name}";
        }
        catch (Exception ex)
        {
            ErrorText = ex.Message;
        }
    }

    private bool CanClassifyFrame() => HasVideo;
    private bool CanCaptureFrame() => HasVideo && CaptureProject != null;

    private WriteableBitmap? _pendingFrame;
    private int _uiUpdateScheduled;
    private int _captureInProgress;
    private int _overlayInProgress;
    private long _lastOverlayMs;

    private void OnFrameReady(WriteableBitmap frame)
    {
        _pendingFrame = frame;
        TrySchedulePanelCapture(frame);
        TryScheduleOverlayUpdate(frame);

        if (Interlocked.CompareExchange(ref _uiUpdateScheduled, 1, 0) != 0)
        {
            return;
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(
            ApplyPendingFrame,
            Avalonia.Threading.DispatcherPriority.Render);
    }

    private void TrySchedulePanelCapture(WriteableBitmap frame)
    {
        if (!AutoCapturePanels || CaptureProject == null || !_services.Config.Current.AutoCapturePanelsOnLiveFeed)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _captureInProgress, 1, 0) != 0)
        {
            return;
        }

        var projectId = CaptureProject.Id;
        _ = Task.Run(async () =>
        {
            try
            {
                var result = await _services.LivePanelCapture
                    .TryCaptureFromFrameAsync(frame, projectId)
                    .ConfigureAwait(false);

                if (result == null || result.SavedCount == 0)
                {
                    return;
                }

                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    PanelsCapturedSession += result.SavedCount;
                    CaptureStatusText =
                        $"Saved {result.SavedCount} panel crop(s) to {CaptureProject?.Name} " +
                        $"({PanelsCapturedSession} this session)";
                    LastClassification = CaptureStatusText;
                    _analysis.NotifyExternalUpdate();
                    PanelsCaptured?.Invoke(projectId, result.SavedAssetIds);
                });
            }
            catch (Exception ex)
            {
                Avalonia.Threading.Dispatcher.UIThread.Post(() => ErrorText = ex.Message);
            }
            finally
            {
                Interlocked.Exchange(ref _captureInProgress, 0);
            }
        });
    }

    private void TryScheduleOverlayUpdate(WriteableBitmap frame)
    {
        if (!ShowLiveOverlays || !_services.Config.Current.ShowLiveOverlays)
        {
            return;
        }

        var now = Environment.TickCount64;
        if (now - _lastOverlayMs < _services.Config.Current.LiveOverlayIntervalMs)
        {
            return;
        }

        if (Interlocked.CompareExchange(ref _overlayInProgress, 1, 0) != 0)
        {
            return;
        }

        _lastOverlayMs = now;
        var cfg = _services.Config.Current;
        _ = Task.Run(() =>
        {
            try
            {
                using var copy = BitmapImageHelpers.Clone(frame);
                _services.LoadModels();
                _services.Detector.EnsureLoaded(cfg.DetectorModelPath);
                var detections = _services.Detector.DetectBitmap(
                    copy,
                    cfg.DetectorConfidence,
                    cfg.DetectorIou);

                var w = copy.PixelSize.Width;
                var h = copy.PixelSize.Height;
                var overlays = detections
                    .OrderByDescending(d => d.DetectorConfidence)
                    .Take(50)
                    .Select(d => new OverlayDetection
                {
                    X = d.X / w,
                    Y = d.Y / h,
                    Width = d.Width / w,
                    Height = d.Height / h,
                    Label = $"{d.DetectorClass} {d.DetectorConfidence * 100:F0}%",
                    Color = CategoryColors.Get(d.DetectorClass),
                }).ToList();

                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    LiveDetections = new ObservableCollection<OverlayDetection>(overlays);
                    OnPropertyChanged(nameof(HasLiveDetections));
                });
            }
            catch
            {
                // Overlay is best-effort; ignore transient inference errors.
            }
            finally
            {
                Interlocked.Exchange(ref _overlayInProgress, 0);
            }
        });
    }

    private void UpdateLiveDetectionsFromResult(AssetInspectionResult result, int width, int height)
    {
        if (width <= 0 || height <= 0)
        {
            return;
        }

        LiveDetections = new ObservableCollection<OverlayDetection>(
            result.Panels.Select(p => new OverlayDetection
            {
                X = p.X / width,
                Y = p.Y / height,
                Width = p.Width / width,
                Height = p.Height / height,
                Label = $"{p.FaultLabel ?? p.DetectorClass} {(p.FaultConfidence ?? p.DetectorConfidence) * 100:F0}%",
                Color = CategoryColors.Get(p.FaultLabel ?? p.DetectorClass),
            }));
        OnPropertyChanged(nameof(HasLiveDetections));
    }

    private void ApplyPendingFrame()
    {
        Interlocked.Exchange(ref _uiUpdateScheduled, 0);
        var frame = Interlocked.Exchange(ref _pendingFrame, null);
        if (frame == null)
        {
            return;
        }

        VideoFrame = frame;
        HasVideo = true;
        Streaming = true;
        ClassifyCurrentFrameCommand.NotifyCanExecuteChanged();
        CaptureFrameCommand.NotifyCanExecuteChanged();

        if (_pendingFrame != null &&
            Interlocked.CompareExchange(ref _uiUpdateScheduled, 1, 0) == 0)
        {
            Avalonia.Threading.Dispatcher.UIThread.Post(
                ApplyPendingFrame,
                Avalonia.Threading.DispatcherPriority.Render);
        }
    }

    private void OnStatsUpdated(StreamStats stats)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            Listening = stats.Listening;
            Streaming = stats.Streaming;
            FrameCount = stats.FrameCount;
            Fps = stats.Fps;
            Resolution = stats.Width > 0 ? $"{stats.Width}x{stats.Height}" : "--";
            ErrorText = stats.LastError;
            StatusText = stats.Streaming
                ? $"Streaming ({stats.Fps:F1} FPS)"
                : stats.PublisherConnected
                    ? "Publisher connected, waiting for video..."
                    : stats.Listening
                        ? "Listening for publisher..."
                        : "RTMP server is stopped";
        });
    }

    public void Dispose() => _receiver?.Dispose();
}
