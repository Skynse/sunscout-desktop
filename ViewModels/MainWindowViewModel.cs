using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SunScout.Desktop.Services;

namespace SunScout.Desktop.ViewModels;

public enum SunScoutTab
{
    Dashboard,
    Projects,
    Analysis,
    Settings,
    LiveFeed,
}

public partial class MainWindowViewModel : ViewModelBase, IDisposable
{
    private readonly AppServices _services;

    private void OnNavigateToLiveFeed() => SelectedTab = SunScoutTab.LiveFeed;

    public MainWindowViewModel(AppServices services)
    {
        _services = services;
        Settings = new SettingsViewModel(services);
        Analysis = new AnalysisViewModel(services);
        LiveFeed = new LiveFeedViewModel(services, Analysis, Settings);
        Dashboard = new DashboardViewModel(services, LiveFeed);
        Projects = new ProjectsViewModel(services);

        Projects.DataChanged += OnDataChanged;
        Projects.NavigateToLiveFeedRequested += OnNavigateToLiveFeed;
        LiveFeed.PanelsCaptured += OnLivePanelsCaptured;
        LiveFeed.PropertyChanged += OnLiveFeedPropertyChanged;
        Projects.PropertyChanged += OnProjectsPropertyChanged;
        _services.InspectionQueue.AssetInspected += OnBackgroundAssetInspected;

        try
        {
            services.LoadModels();
            Analysis.UpdateModelStatus();
            Dashboard.Refresh();
        }
        catch
        {
            Dashboard.Refresh();
        }
    }

    public AppServices Services => _services;
    public SettingsViewModel Settings { get; }
    public AnalysisViewModel Analysis { get; }
    public LiveFeedViewModel LiveFeed { get; }
    public DashboardViewModel Dashboard { get; }
    public ProjectsViewModel Projects { get; }

    public Services.InspectionProgressService InspectionProgress => _services.InspectionProgress;

    [ObservableProperty] private SunScoutTab _selectedTab = SunScoutTab.Dashboard;

    private bool _syncingProjectSelection;

    partial void OnSelectedTabChanged(SunScoutTab value)
    {
        if (value == SunScoutTab.Dashboard)
        {
            Dashboard.Refresh();
        }
        else if (value == SunScoutTab.Projects)
        {
            Projects.RefreshProjects();
        }
        else if (value == SunScoutTab.Analysis)
        {
            Analysis.RefreshProjects();
            Analysis.UpdateModelStatus();
        }
        else if (value == SunScoutTab.LiveFeed)
        {
            LiveFeed.RefreshProjects();
            LiveFeed.UpdatePublishUrl();
        }
        else if (value == SunScoutTab.Settings)
        {
            Settings.LoadFromConfig();
        }
    }

    [RelayCommand]
    private void SelectTab(SunScoutTab tab) => SelectedTab = tab;

    private void OnDataChanged()
    {
        Dashboard.Refresh();
        Analysis.NotifyExternalUpdate();
    }

    private void OnLivePanelsCaptured(long projectId, IReadOnlyList<long> assetIds)
    {
        Projects.NotifyAssetsAdded(projectId, assetIds);
        OnDataChanged();
    }

    private void OnLiveFeedPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_syncingProjectSelection ||
            e.PropertyName != nameof(LiveFeedViewModel.CaptureProject) ||
            LiveFeed.CaptureProject == null ||
            Projects.SelectedProject?.Id == LiveFeed.CaptureProject.Id)
        {
            return;
        }

        _syncingProjectSelection = true;
        try
        {
            Projects.SelectedProject = Projects.Projects.FirstOrDefault(p => p.Id == LiveFeed.CaptureProject.Id)
                ?? Projects.SelectedProject;
        }
        finally
        {
            _syncingProjectSelection = false;
        }
    }

    private void OnProjectsPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_syncingProjectSelection ||
            e.PropertyName != nameof(ProjectsViewModel.SelectedProject) ||
            Projects.SelectedProject == null ||
            LiveFeed.CaptureProject?.Id == Projects.SelectedProject.Id)
        {
            return;
        }

        _syncingProjectSelection = true;
        try
        {
            LiveFeed.CaptureProject = LiveFeed.Projects.FirstOrDefault(p => p.Id == Projects.SelectedProject.Id)
                ?? LiveFeed.CaptureProject;
        }
        finally
        {
            _syncingProjectSelection = false;
        }
    }

    private void OnBackgroundAssetInspected(long assetId)
    {
        Projects.NotifyAssetInspected(assetId);
        OnDataChanged();
    }

    public void Dispose()
    {
        Projects.DataChanged -= OnDataChanged;
        Projects.NavigateToLiveFeedRequested -= OnNavigateToLiveFeed;
        LiveFeed.PanelsCaptured -= OnLivePanelsCaptured;
        LiveFeed.PropertyChanged -= OnLiveFeedPropertyChanged;
        Projects.PropertyChanged -= OnProjectsPropertyChanged;
        _services.InspectionQueue.AssetInspected -= OnBackgroundAssetInspected;
        LiveFeed.Dispose();
        _services.Dispose();
    }
}
