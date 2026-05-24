namespace SunScout.Desktop.Services;

public sealed class AppServices : IDisposable
{
    public ConfigService Config { get; } = new();
    public DatabaseService Database { get; } = new();
    public ImageStorageService Images { get; } = new();
    public ExportService Export { get; }
    public PanelClassifierService Classifier { get; } = new();
    public YoloPanelDetectorService Detector { get; } = new();
    public InspectionPipelineService Pipeline { get; }
    public LivePanelCaptureService LivePanelCapture { get; }
    public InspectionProgressService InspectionProgress { get; } = new();
    public AssetInspectionQueueService InspectionQueue { get; }

    public AppServices()
    {
        Export = new ExportService(Database);
        Pipeline = new InspectionPipelineService(Detector, Classifier, Config);
        LivePanelCapture = new LivePanelCaptureService(this);
        InspectionQueue = new AssetInspectionQueueService(this, InspectionProgress);
    }

    public void Initialize()
    {
        Config.Load();
        AppPaths.Configure(Config.Current);
        Database.Initialize();
    }

    public void LoadModels()
    {
        Classifier.EnsureLoaded(Config.Current.ClassifierModelPath);
        Detector.EnsureLoaded(Config.Current.DetectorModelPath);
    }

    public void Dispose()
    {
        Classifier.Dispose();
        Detector.Dispose();
        InspectionQueue.Dispose();
    }
}
