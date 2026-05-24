using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SunScout.Desktop.Models;
using SunScout.Desktop.Services;
using System.Collections.ObjectModel;

namespace SunScout.Desktop.ViewModels;

public partial class AssetDetailViewModel : ViewModelBase
{
    private readonly AppServices _services;
    private readonly Dataset _dataset;
    private readonly long _assetId;

    public AssetDetailViewModel(AppServices services, Dataset dataset, DatasetAsset asset)
    {
        _services = services;
        _dataset = dataset;
        _assetId = asset.Id;
        Title = asset.OriginalName;
        UserLabel = asset.UserLabel;
        Notes = asset.Notes;
        PredictedLabel = asset.PredictedLabel ?? "—";
        ConfidenceText = asset.PredictedConfidence.HasValue
            ? $"{asset.PredictedConfidence.Value * 100:F1}%"
            : "—";
        MatchStatus = asset.LabelMatchesPrediction
            ? "Label matches prediction"
            : asset.IsLabeled && asset.HasPrediction
                ? "Label mismatch"
                : asset.HasPrediction
                    ? "Prediction only"
                    : "Not analyzed";

        var absolutePath = services.Images.GetAbsolutePath(asset.FilePath);
        if (File.Exists(absolutePath))
        {
            Image = new Bitmap(absolutePath);
            ImagePath = absolutePath;
        }

        Labels = new ObservableCollection<string>(_dataset.Labels);
        Detections = new ObservableCollection<DetectionOverlayViewModel>(
            services.Database.GetAssetDetections(asset.Id)
                .Select(d => new DetectionOverlayViewModel(d)));
        PanelSummary = Detections.Count > 0
            ? $"{Detections.Count} panels detected"
            : "No panel detections (whole-image classification used)";
    }

    public Bitmap? Image { get; }
    public string ImagePath { get; } = string.Empty;
    public ObservableCollection<string> Labels { get; }
    public ObservableCollection<DetectionOverlayViewModel> Detections { get; }

    [ObservableProperty] private string _title;
    [ObservableProperty] private string _userLabel;
    [ObservableProperty] private string _notes;
    [ObservableProperty] private string _predictedLabel;
    [ObservableProperty] private string _confidenceText;
    [ObservableProperty] private string _matchStatus;
    [ObservableProperty] private string _panelSummary;
    [ObservableProperty] private string? _errorText;
    [ObservableProperty] private bool _isReinspecting;

    [RelayCommand]
    private async Task SaveAsync()
    {
        try
        {
            _services.Database.UpdateAssetLabel(_assetId, UserLabel, Notes);
            await Task.CompletedTask;
        }
        catch (Exception ex)
        {
            ErrorText = ex.Message;
        }
    }

    [RelayCommand(CanExecute = nameof(CanReinspect))]
    private async Task ReinspectAsync()
    {
        IsReinspecting = true;
        ReinspectCommand.NotifyCanExecuteChanged();
        ErrorText = null;
        try
        {
            await Task.Run(_services.LoadModels).ConfigureAwait(false);
            await _services.InspectionQueue.EnqueueBatchAsync([_assetId], force: true).ConfigureAwait(false);

            await Avalonia.Threading.Dispatcher.UIThread.InvokeAsync(() =>
            {
                var asset = _services.Database.GetAsset(_assetId)!;
                var result = _services.Database.GetAssetDetections(_assetId);
                PredictedLabel = asset.PredictedLabel ?? "—";
                ConfidenceText = asset.PredictedConfidence.HasValue
                    ? $"{asset.PredictedConfidence.Value * 100:F1}%"
                    : "—";
                MatchStatus = asset.LabelMatchesPrediction
                    ? "Label matches prediction"
                    : asset.IsLabeled && asset.HasPrediction
                        ? "Label mismatch"
                        : asset.HasPrediction
                            ? "Prediction only"
                            : "Not analyzed";

                Detections.Clear();
                foreach (var detection in result)
                {
                    Detections.Add(new DetectionOverlayViewModel(detection));
                }

                PanelSummary = Detections.Count > 0
                    ? $"{Detections.Count} panels detected"
                    : "No panel detections (whole-image classification used)";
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
                IsReinspecting = false;
                ReinspectCommand.NotifyCanExecuteChanged();
            });
        }
    }

    private bool CanReinspect() => !IsReinspecting && !_services.InspectionProgress.IsRunning;
}

public sealed class DetectionOverlayViewModel
{
    public DetectionOverlayViewModel(PanelDetection detection)
    {
        ClassName = detection.DetectorClass;
        DetectorConfidence = $"{detection.DetectorConfidence * 100:F0}%";
        FaultLabel = detection.FaultLabel ?? "—";
        FaultConfidence = detection.FaultConfidence.HasValue
            ? $"{detection.FaultConfidence.Value * 100:F0}%"
            : "—";
        X = detection.X;
        Y = detection.Y;
        Width = detection.Width;
        Height = detection.Height;
        Color = CategoryColors.Get(detection.FaultLabel ?? detection.DetectorClass);
    }

    public DetectionOverlayViewModel(PanelDetectionResult panel)
    {
        ClassName = panel.DetectorClass;
        DetectorConfidence = $"{panel.DetectorConfidence * 100:F0}%";
        FaultLabel = panel.FaultLabel ?? "—";
        FaultConfidence = panel.FaultConfidence.HasValue
            ? $"{panel.FaultConfidence.Value * 100:F0}%"
            : "—";
        X = panel.X;
        Y = panel.Y;
        Width = panel.Width;
        Height = panel.Height;
        Color = CategoryColors.Get(panel.FaultLabel ?? panel.DetectorClass);
    }

    public string ClassName { get; }
    public string DetectorConfidence { get; }
    public string FaultLabel { get; }
    public string FaultConfidence { get; }
    public float X { get; }
    public float Y { get; }
    public float Width { get; }
    public float Height { get; }
    public string Color { get; }
}
