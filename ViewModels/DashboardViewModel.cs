using CommunityToolkit.Mvvm.ComponentModel;
using SunScout.Desktop.Services;

namespace SunScout.Desktop.ViewModels;

public partial class DashboardViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly LiveFeedViewModel _liveFeed;

    public DashboardViewModel(AppServices services, LiveFeedViewModel liveFeed)
    {
        _services = services;
        _liveFeed = liveFeed;
        Refresh();
    }

    [ObservableProperty] private string _modelStatus = "Not loaded";
    [ObservableProperty] private string _detectorStatus = "Not loaded";
    [ObservableProperty] private string _rtmpStatus = "Stopped";
    [ObservableProperty] private string _publishUrl = "--";
    [ObservableProperty] private string _dataDirectory = AppPaths.DataDirectory;
    [ObservableProperty] private int _projectCount;
    [ObservableProperty] private int _assetCount;
    [ObservableProperty] private int _labeledCount;
    [ObservableProperty] private int _analyzedCount;
    [ObservableProperty] private int _faultCount;
    [ObservableProperty] private string _workflowHint =
        "Import images in Projects, run YOLO + classifier in Analysis, export labeled zip for retraining.";

    public void Refresh()
    {
        try
        {
            _services.LoadModels();
            ModelStatus = "EfficientNet classifier ready";
            DetectorStatus = "YOLO panel detector ready";
        }
        catch (Exception ex)
        {
            ModelStatus = _services.Classifier.LoadError ?? ex.Message;
            DetectorStatus = _services.Detector.LoadError ?? ex.Message;
        }

        var stats = _services.Database.GetPortfolioStats();
        ProjectCount = stats.ProjectCount;
        AssetCount = stats.AssetCount;
        LabeledCount = stats.LabeledCount;
        AnalyzedCount = stats.AnalyzedCount;
        FaultCount = stats.FaultCount;
        DataDirectory = AppPaths.DataDirectory;

        if (!_liveFeed.ServerRunning)
        {
            RtmpStatus = "Stopped";
        }
        else if (_liveFeed.HasVideo)
        {
            RtmpStatus = $"Streaming at {_liveFeed.Fps:F1} FPS";
        }
        else
        {
            RtmpStatus = "Listening for publisher";
        }

        PublishUrl = _liveFeed.ServerRunning ? _liveFeed.PublishUrl : "Start Live Feed to get publish URL";
    }
}
