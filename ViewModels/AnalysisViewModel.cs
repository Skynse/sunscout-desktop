using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SunScout.Desktop.Models;
using SunScout.Desktop.Services;
using System.Collections.ObjectModel;

namespace SunScout.Desktop.ViewModels;

public partial class RunHistoryItemViewModel : ObservableObject
{
    public RunHistoryItemViewModel(DatasetRun run)
    {
        Id = run.Id;
        Created = run.CreatedAt.ToLocalTime().ToString("g");
        Status = run.Status;
        Summary = run.Summary;
        AssetCount = run.AssetCount;
        DefectCount = run.DefectCount;
        HealthyCount = run.HealthyCount;
        StatusColor = run.Status == "clear" ? "#4CAF50" : "#F44336";
    }

    public long Id { get; }
    public string Created { get; }
    public string Status { get; }
    public string Summary { get; }
    public int AssetCount { get; }
    public int DefectCount { get; }
    public int HealthyCount { get; }
    public string StatusColor { get; }
}

public partial class PredictionBreakdownItem : ObservableObject
{
    public PredictionBreakdownItem(string label, int count)
    {
        Label = label;
        Count = count;
        Color = CategoryColors.Get(label);
    }

    public string Label { get; }
    public int Count { get; }
    public string Color { get; }
}

public partial class AnalysisViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public AnalysisViewModel(AppServices services)
    {
        _services = services;
        _services.InspectionProgress.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(InspectionProgressService.IsRunning)
                or nameof(InspectionProgressService.ProgressFraction))
            {
                OnPropertyChanged(nameof(IsOperationBlocked));
            }
        };
        RefreshProjects();
        UpdateModelStatus();
    }

    public InspectionProgressService InspectionProgress => _services.InspectionProgress;
    public bool IsOperationBlocked => IsBusy || InspectionProgress.IsRunning;

    [ObservableProperty] private ObservableCollection<ProjectItemViewModel> _projects = [];
    [ObservableProperty] private ProjectItemViewModel? _selectedProject;
    [ObservableProperty] private ObservableCollection<RunHistoryItemViewModel> _runHistory = [];
    [ObservableProperty] private ObservableCollection<PredictionBreakdownItem> _predictionBreakdown = [];
    [ObservableProperty] private string _modelStatus = "Loading models...";
    [ObservableProperty] private string? _errorText;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _pipelineDescription =
        "YOLO panel detection → EfficientNet fault classification on each detected panel.";

    public bool HasProject => SelectedProject != null;

    partial void OnSelectedProjectChanged(ProjectItemViewModel? value)
    {
        LoadProjectAnalysis();
        OnPropertyChanged(nameof(HasProject));
    }

    public void RefreshProjects()
    {
        var selectedId = SelectedProject?.Id;
        Projects = new ObservableCollection<ProjectItemViewModel>(
            _services.Database.GetDatasets().Select(d => new ProjectItemViewModel(d)));
        SelectedProject = selectedId.HasValue
            ? Projects.FirstOrDefault(p => p.Id == selectedId.Value) ?? Projects.FirstOrDefault()
            : Projects.FirstOrDefault();
    }

    public void UpdateModelStatus()
    {
        try
        {
            _services.LoadModels();
            ModelStatus =
                $"YOLO detector ready · EfficientNet classifier ready · Data: {AppPaths.DataDirectory}";
            ErrorText = null;
        }
        catch (Exception ex)
        {
            ModelStatus = "Model load failed";
            ErrorText = ex.Message;
        }
    }

    private void LoadProjectAnalysis()
    {
        RunHistory.Clear();
        PredictionBreakdown.Clear();
        if (SelectedProject == null)
        {
            return;
        }

        RunHistory = new ObservableCollection<RunHistoryItemViewModel>(
            _services.Database.GetRuns(SelectedProject.Id).Select(r => new RunHistoryItemViewModel(r)));

        var assets = _services.Database.GetDatasetAssets(SelectedProject.Id)
            .Where(a => a.HasPrediction)
            .ToList();
        PredictionBreakdown = new ObservableCollection<PredictionBreakdownItem>(
            assets.GroupBy(a => a.PredictedLabel ?? "Unknown")
                .OrderByDescending(g => g.Count())
                .Select(g => new PredictionBreakdownItem(g.Key!, g.Count())));
    }

    [RelayCommand(CanExecute = nameof(CanRunAnalysis))]
    private async Task RunProjectAnalysisAsync()
    {
        if (SelectedProject == null)
        {
            return;
        }

        IsBusy = true;
        ErrorText = null;
        RunProjectAnalysisCommand.NotifyCanExecuteChanged();
        try
        {
            await Task.Run(_services.LoadModels).ConfigureAwait(false);
            var assetIds = _services.Database.GetDatasetAssets(SelectedProject.Id).Select(a => a.Id).ToList();
            await _services.InspectionQueue.EnqueueBatchAsync(assetIds, force: true).ConfigureAwait(false);

            var projectId = SelectedProject.Id;
            await Task.Run(() =>
            {
                var assets = _services.Database.GetDatasetAssets(projectId);
                var (status, summary, recommendations) = InsightService.BuildRunInsights(assets);
                _services.Database.InsertRun(new DatasetRun
                {
                    DatasetId = projectId,
                    Status = status,
                    AssetCount = assets.Count,
                    DefectCount = assets.Count(a => !CategoryColors.IsHealthy(a.PredictedLabel)),
                    HealthyCount = assets.Count(a => CategoryColors.IsHealthy(a.PredictedLabel)),
                    Summary = summary,
                    Recommendations = recommendations,
                    CreatedAt = DateTimeOffset.UtcNow,
                });
            }).ConfigureAwait(false);

            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
            {
                RefreshProjects();
                LoadProjectAnalysis();
            });
        }
        catch (Exception ex)
        {
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() => ErrorText = ex.Message);
        }
        finally
        {
            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
            {
                IsBusy = false;
                RunProjectAnalysisCommand.NotifyCanExecuteChanged();
            });
        }
    }

    private bool CanRunAnalysis() => HasProject && !IsOperationBlocked;

    partial void OnIsBusyChanged(bool value) => RunProjectAnalysisCommand.NotifyCanExecuteChanged();

    internal void NotifyExternalUpdate()
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            RefreshProjects();
            LoadProjectAnalysis();
        });
    }
}
