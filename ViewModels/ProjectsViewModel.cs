using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SunScout.Desktop.Models;
using SunScout.Desktop.Services;
using System.Collections.ObjectModel;

namespace SunScout.Desktop.ViewModels;

public partial class ProjectItemViewModel : ObservableObject
{
    public ProjectItemViewModel(Dataset dataset)
    {
        Id = dataset.Id;
        UpdateFrom(dataset);
    }

    public long Id { get; }
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _description = string.Empty;
    [ObservableProperty] private int _assets;
    [ObservableProperty] private int _labeled;
    [ObservableProperty] private int _analyzed;
    [ObservableProperty] private string _updated = string.Empty;
    public string SourceType { get; private set; } = "mixed";

    public string Subtitle => $"{Assets} assets · {Labeled} labeled · {Analyzed} analyzed";

    partial void OnAssetsChanged(int value) => OnPropertyChanged(nameof(Subtitle));
    partial void OnLabeledChanged(int value) => OnPropertyChanged(nameof(Subtitle));
    partial void OnAnalyzedChanged(int value) => OnPropertyChanged(nameof(Subtitle));

    public void UpdateFrom(Dataset dataset)
    {
        Name = dataset.Name;
        Description = dataset.Description;
        Assets = dataset.AssetCount;
        Labeled = dataset.LabeledCount;
        Analyzed = dataset.AnalyzedCount;
        Updated = dataset.UpdatedAt.ToLocalTime().ToString("g");
        SourceType = dataset.SourceType;
    }
}

public partial class AssetItemViewModel : ObservableObject
{
    public AssetItemViewModel(DatasetAsset asset)
    {
        Id = asset.Id;
        FilePath = asset.FilePath;
        RefreshFrom(asset);
    }

    public long Id { get; }
    public string FilePath { get; }

    [ObservableProperty] private string _originalName = string.Empty;
    [ObservableProperty] private string _userLabel = string.Empty;
    [ObservableProperty] private string _predictedLabel = "—";
    [ObservableProperty] private double? _predictedConfidence;
    [ObservableProperty] private string _confidenceText = "—";
    [ObservableProperty] private string _analysisStatus = "pending";
    [ObservableProperty] private int _panelCount;
    [ObservableProperty] private bool _isLabeled;
    [ObservableProperty] private string _matchStatus = "Pending";
    [ObservableProperty] private string _labelColor = "#6C8EBF";
    [ObservableProperty] private string _predictionColor = "#6C8EBF";

    [ObservableProperty] private IImage? _thumbnail;
    [ObservableProperty] private IImage? _previewImage;

    public void RefreshFrom(DatasetAsset asset)
    {
        OriginalName = asset.OriginalName;
        UserLabel = asset.UserLabel;
        PredictedLabel = asset.PredictedLabel ?? "—";
        PredictedConfidence = asset.PredictedConfidence;
        ConfidenceText = asset.PredictedConfidence.HasValue
            ? $"{asset.PredictedConfidence.Value * 100:F0}%"
            : "—";
        AnalysisStatus = asset.AnalysisStatus;
        PanelCount = asset.PanelCount;
        IsLabeled = asset.IsLabeled;
        MatchStatus = !asset.HasPrediction
            ? "Pending"
            : asset.LabelMatchesPrediction
                ? "Match"
                : asset.IsLabeled
                    ? "Mismatch"
                    : "Predicted";
        LabelColor = CategoryColors.Get(asset.UserLabel);
        PredictionColor = CategoryColors.Get(asset.PredictedLabel);
    }

    public async Task LoadImagesAsync(ImageStorageService images)
    {
        try
        {
            var path = images.GetAbsolutePath(FilePath);
            await Task.Run(() =>
            {
                var (thumb, preview) = BitmapImageHelpers.LoadScaledPair(path, 72, 320);
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    PreviewImage = preview;
                    Thumbnail = thumb;
                });
            }).ConfigureAwait(false);
        }
        catch
        {
            // Missing or unreadable image.
        }
    }
}

public partial class ProjectsViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public ProjectsViewModel(AppServices services)
    {
        _services = services;
        Assets.CollectionChanged += (_, _) => NotifyAssetViewState();
        _services.InspectionProgress.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(InspectionProgressService.IsRunning)
                or nameof(InspectionProgressService.ProgressFraction))
            {
                OnPropertyChanged(nameof(IsOperationBlocked));
                InspectAllCommand.NotifyCanExecuteChanged();
                InspectSelectedCommand.NotifyCanExecuteChanged();
            }
        };
        RefreshProjects();
    }

    public InspectionProgressService InspectionProgress => _services.InspectionProgress;
    public bool IsOperationBlocked => IsBusy || InspectionProgress.IsRunning;

    public event Action? DataChanged;

    [ObservableProperty]
    private ObservableCollection<ProjectItemViewModel> _projects = [];

    [ObservableProperty]
    private ProjectItemViewModel? _selectedProject;

    [ObservableProperty]
    private ObservableCollection<AssetItemViewModel> _assets = [];

    [ObservableProperty]
    private AssetItemViewModel? _selectedAsset;

    [ObservableProperty]
    private string _workspaceTitle = "Select a project";

    [ObservableProperty]
    private string _workspaceSubtitle = "Create or open a project to import drone imagery and build a labeled dataset.";

    [ObservableProperty]
    private string? _errorText;

    [ObservableProperty]
    private bool _isBusy;

    public bool HasProjects => Projects.Count > 0;
    public bool HasSelection => SelectedProject != null;
    public bool HasAssets => Assets.Count > 0;
    public bool ShowEmptyProjectState => HasSelection && !HasAssets;

    public event Action? NavigateToLiveFeedRequested;

    partial void OnSelectedProjectChanged(ProjectItemViewModel? value)
    {
        RunOnUi(LoadAssetsForSelectionCore);
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(ShowEmptyProjectState));
    }

    partial void OnProjectsChanged(ObservableCollection<ProjectItemViewModel> value) =>
        OnPropertyChanged(nameof(HasProjects));

    partial void OnAssetsChanged(ObservableCollection<AssetItemViewModel> value) =>
        NotifyAssetViewState();

    private void NotifyAssetViewState()
    {
        OnPropertyChanged(nameof(HasAssets));
        OnPropertyChanged(nameof(ShowEmptyProjectState));
    }

    [RelayCommand]
    private void GoToLiveFeed() => NavigateToLiveFeedRequested?.Invoke();

    public void RefreshProjects()
    {
        RunOnUi(RefreshProjectsCore);
    }

    private void RefreshProjectsCore()
    {
        var selectedId = SelectedProject?.Id;
        var datasets = _services.Database.GetDatasets();
        var datasetById = datasets.ToDictionary(d => d.Id);

        foreach (var project in Projects.ToList())
        {
            if (!datasetById.ContainsKey(project.Id))
            {
                Projects.Remove(project);
            }
        }

        var knownIds = Projects.Select(p => p.Id).ToHashSet();
        foreach (var dataset in datasets)
        {
            if (knownIds.Contains(dataset.Id))
            {
                Projects.First(p => p.Id == dataset.Id).UpdateFrom(dataset);
            }
            else
            {
                Projects.Insert(0, new ProjectItemViewModel(dataset));
            }
        }

        SelectedProject = selectedId.HasValue
            ? Projects.FirstOrDefault(p => p.Id == selectedId.Value) ?? Projects.FirstOrDefault()
            : Projects.FirstOrDefault();

        OnPropertyChanged(nameof(HasProjects));

        if (SelectedProject != null)
        {
            LoadAssetsForSelectionCore();
        }
    }

    private void LoadAssetsForSelection()
    {
        RunOnUi(LoadAssetsForSelectionCore);
    }

    private void LoadAssetsForSelectionCore()
    {
        if (SelectedProject == null)
        {
            Assets.Clear();
            WorkspaceTitle = "Select a project";
            WorkspaceSubtitle = "Create or open a project to import drone imagery and build a labeled dataset.";
            OnPropertyChanged(nameof(HasAssets));
            OnPropertyChanged(nameof(ShowEmptyProjectState));
            return;
        }

        WorkspaceTitle = SelectedProject.Name;
        WorkspaceSubtitle = string.IsNullOrWhiteSpace(SelectedProject.Description)
            ? $"{SelectedProject.Assets} assets in this project"
            : $"{SelectedProject.Description} · {SelectedProject.Assets} assets";

        var datasetAssets = _services.Database.GetDatasetAssets(SelectedProject.Id);
        var selectedId = SelectedAsset?.Id;

        Assets.Clear();
        foreach (var asset in datasetAssets)
        {
            var vm = new AssetItemViewModel(asset);
            Assets.Add(vm);
            _ = vm.LoadImagesAsync(_services.Images);
        }

        SelectedAsset = selectedId.HasValue
            ? Assets.FirstOrDefault(a => a.Id == selectedId.Value)
            : null;

        OnPropertyChanged(nameof(HasAssets));
        OnPropertyChanged(nameof(ShowEmptyProjectState));
    }

    public void NotifyAssetsAdded(long projectId, IReadOnlyList<long> assetIds)
    {
        RunOnUi(() =>
        {
            RefreshProjectsCore();

            if (SelectedProject?.Id != projectId)
            {
                DataChanged?.Invoke();
                return;
            }

            var existingIds = Assets.Select(a => a.Id).ToHashSet();
            foreach (var assetId in assetIds)
            {
                if (existingIds.Contains(assetId))
                {
                    continue;
                }

                var asset = _services.Database.GetAsset(assetId);
                if (asset == null)
                {
                    continue;
                }

                var vm = new AssetItemViewModel(asset);
                Assets.Insert(0, vm);
                _ = vm.LoadImagesAsync(_services.Images);
                existingIds.Add(assetId);
            }

            NotifyAssetViewState();
            DataChanged?.Invoke();
        });
    }

    public void NotifyAssetInspected(long assetId)
    {
        RunOnUi(() =>
        {
            var asset = _services.Database.GetAsset(assetId);
            if (asset == null)
            {
                RefreshProjectsCore();
                DataChanged?.Invoke();
                return;
            }

            RefreshProjectsCore();

            if (SelectedProject?.Id != asset.DatasetId)
            {
                DataChanged?.Invoke();
                return;
            }

            var existing = Assets.FirstOrDefault(a => a.Id == assetId);
            if (existing != null)
            {
                existing.RefreshFrom(asset);
            }
            else
            {
                var vm = new AssetItemViewModel(asset);
                Assets.Insert(0, vm);
                _ = vm.LoadImagesAsync(_services.Images);
                OnPropertyChanged(nameof(HasAssets));
                OnPropertyChanged(nameof(ShowEmptyProjectState));
            }

            DataChanged?.Invoke();
        });
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(IsOperationBlocked));
        InspectAllCommand.NotifyCanExecuteChanged();
        InspectSelectedCommand.NotifyCanExecuteChanged();
    }

    private static void RunOnUi(Action action)
    {
        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            action();
            return;
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(action);
    }

    [RelayCommand]
    private async Task CreateProjectAsync()
    {
        var dialog = new Views.Dialogs.CreateProjectDialog();
        if (Avalonia.Application.Current?.ApplicationLifetime is not
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            return;
        }

        var result = await dialog.ShowDialog<Views.Dialogs.CreateProjectResult?>(desktop.MainWindow!);
        if (result == null)
        {
            return;
        }

        _services.Database.CreateDataset(result.Name, result.Description, result.SourceType);
        RefreshProjects();
        DataChanged?.Invoke();
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task ImportImagesAsync()
    {
        if (SelectedProject == null)
        {
            return;
        }

        var paths = await PickImagesAsync();
        if (paths.Count == 0)
        {
            return;
        }

        IsBusy = true;
        ErrorText = null;
        try
        {
            foreach (var path in paths)
            {
                var stored = _services.Images.SaveAssetImage(path, Path.GetFileName(path));
                var assetId = _services.Database.InsertAsset(
                    SelectedProject.Id,
                    stored,
                    Path.GetFileName(path),
                    SelectedProject.SourceType);

                if (_services.Config.Current.AutoRunInspectionOnImport)
                {
                    _services.InspectionQueue.Enqueue(assetId);
                }
            }

            RefreshProjects();
            LoadAssetsForSelection();
            DataChanged?.Invoke();
        }
        catch (Exception ex)
        {
            ErrorText = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanInspectAll))]
    private async Task InspectAllAsync()
    {
        if (SelectedProject == null)
        {
            return;
        }

        IsBusy = true;
        ErrorText = null;
        try
        {
            await Task.Run(_services.LoadModels).ConfigureAwait(true);
            var assetIds = _services.Database.GetDatasetAssets(SelectedProject.Id).Select(a => a.Id).ToList();
            await _services.InspectionQueue.EnqueueBatchAsync(assetIds, force: true).ConfigureAwait(true);

            var assets = _services.Database.GetDatasetAssets(SelectedProject.Id);
            var (status, summary, recommendations) = InsightService.BuildRunInsights(assets);
            _services.Database.InsertRun(new DatasetRun
            {
                DatasetId = SelectedProject.Id,
                Status = status,
                AssetCount = assets.Count,
                DefectCount = assets.Count(a => !CategoryColors.IsHealthy(a.PredictedLabel)),
                HealthyCount = assets.Count(a => CategoryColors.IsHealthy(a.PredictedLabel)),
                Summary = summary,
                Recommendations = recommendations,
                CreatedAt = DateTimeOffset.UtcNow,
            });

            RefreshProjects();
            LoadAssetsForSelection();
            DataChanged?.Invoke();
        }
        catch (Exception ex)
        {
            ErrorText = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanInspectAsset))]
    private async Task InspectSelectedAsync()
    {
        if (SelectedAsset == null)
        {
            return;
        }

        IsBusy = true;
        ErrorText = null;
        try
        {
            await Task.Run(_services.LoadModels).ConfigureAwait(true);
            await _services.InspectionQueue.EnqueueBatchAsync([SelectedAsset.Id], force: true)
                .ConfigureAwait(true);
            RefreshProjects();
            LoadAssetsForSelection();
            SelectedAsset = Assets.FirstOrDefault(a => a.Id == SelectedAsset.Id);
            DataChanged?.Invoke();
        }
        catch (Exception ex)
        {
            ErrorText = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanOpenAsset))]
    private async Task OpenAssetAsync()
    {
        if (SelectedAsset == null || SelectedProject == null)
        {
            return;
        }

        var asset = _services.Database.GetAsset(SelectedAsset.Id);
        if (asset == null)
        {
            return;
        }

        var dataset = _services.Database.GetDataset(SelectedProject.Id)!;
        var vm = new AssetDetailViewModel(_services, dataset, asset);
        var window = new Views.AssetDetailWindow { DataContext = vm };
        window.Closed += (_, _) =>
        {
            RefreshProjects();
            LoadAssetsForSelection();
            DataChanged?.Invoke();
        };
        window.Show();
        await Task.CompletedTask;
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private async Task ExportProjectAsync()
    {
        if (SelectedProject == null)
        {
            return;
        }

        if (Avalonia.Application.Current?.ApplicationLifetime is not
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            return;
        }

        var topLevel = Avalonia.Controls.TopLevel.GetTopLevel(desktop.MainWindow);
        if (topLevel == null)
        {
            return;
        }

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = "Export labeled dataset",
            DefaultExtension = "zip",
            SuggestedFileName = $"{SelectedProject.Name}.zip",
            FileTypeChoices =
            [
                new Avalonia.Platform.Storage.FilePickerFileType("Zip archive") { Patterns = ["*.zip"] },
            ],
        });

        if (file == null)
        {
            return;
        }

        IsBusy = true;
        ErrorText = null;
        try
        {
            await _services.Export.ExportProjectZipAsync(SelectedProject.Id, file.Path.LocalPath);
        }
        catch (Exception ex)
        {
            ErrorText = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(HasSelection))]
    private void DeleteProject()
    {
        if (SelectedProject == null)
        {
            return;
        }

        _services.Database.DeleteDataset(SelectedProject.Id);
        SelectedProject = null;
        RefreshProjects();
        DataChanged?.Invoke();
    }

    private bool CanInspectAsset() => SelectedAsset != null && !IsOperationBlocked;
    private bool CanInspectAll() => HasSelection && !IsOperationBlocked;
    private bool CanOpenAsset() => SelectedAsset != null;

    private static async Task<IReadOnlyList<string>> PickImagesAsync()
    {
        if (Avalonia.Application.Current?.ApplicationLifetime is not
            Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            return [];
        }

        var topLevel = Avalonia.Controls.TopLevel.GetTopLevel(desktop.MainWindow);
        if (topLevel == null)
        {
            return [];
        }

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Import images",
            AllowMultiple = true,
            FileTypeFilter =
            [
                new Avalonia.Platform.Storage.FilePickerFileType("Images")
                {
                    Patterns = ["*.png", "*.jpg", "*.jpeg", "*.webp", "*.bmp"],
                },
            ],
        });

        return files.Select(f => f.Path.LocalPath).ToList();
    }
}
