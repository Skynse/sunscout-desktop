using Avalonia;
using Avalonia.Media.Imaging;
using SunScout.Desktop.Models;

namespace SunScout.Desktop.Services;

public sealed class LivePanelCaptureService
{
    private readonly AppServices _services;
    private long _lastScanAtMs;
    private readonly List<(Rect Box, long SavedAtMs)> _recentBoxes = [];
    private readonly object _lock = new();

    public LivePanelCaptureService(AppServices services)
    {
        _services = services;
    }

    public sealed record CaptureBatchResult(
        int SavedCount,
        IReadOnlyList<string> SavedNames,
        IReadOnlyList<long> SavedAssetIds);

    public async Task<CaptureBatchResult?> TryCaptureFromFrameAsync(
        WriteableBitmap frame,
        long datasetId,
        CancellationToken cancellationToken = default)
    {
        var cfg = _services.Config.Current;
        if (!cfg.AutoCapturePanelsOnLiveFeed)
        {
            return null;
        }

        var now = Environment.TickCount64;
        lock (_lock)
        {
            if (now - _lastScanAtMs < cfg.PanelCaptureIntervalMs)
            {
                return null;
            }

            _lastScanAtMs = now;
        }

        using var frameCopy = await Task.Run(() => BitmapImageHelpers.Clone(frame), cancellationToken)
            .ConfigureAwait(false);

        return await Task.Run(
            () => CapturePanels(frameCopy, datasetId, cfg, cancellationToken),
            cancellationToken).ConfigureAwait(false);
    }

    public void ResetSession()
    {
        lock (_lock)
        {
            _lastScanAtMs = 0;
            _recentBoxes.Clear();
        }
    }

    private CaptureBatchResult CapturePanels(
        WriteableBitmap frame,
        long datasetId,
        AppConfig cfg,
        CancellationToken cancellationToken)
    {
        _services.LoadModels();
        _services.Detector.EnsureLoaded(cfg.DetectorModelPath);

        var detections = _services.Detector.DetectBitmap(
            frame,
            cfg.DetectorConfidence,
            cfg.DetectorIou);

        if (detections.Count == 0)
        {
            return new CaptureBatchResult(0, [], []);
        }

        var maxPanels = Math.Max(1, cfg.MaxPanelsPerCapture);
        var ranked = detections
            .OrderByDescending(d => d.DetectorConfidence)
            .Take(maxPanels)
            .ToList();

        var savedNames = new List<string>();
        var savedAssetIds = new List<long>();
        var enqueuedIds = new List<long>();
        var stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
        var index = 0;

        lock (_lock)
        {
            PruneRecentBoxes(cfg.PanelCaptureIntervalMs * 4);
        }

        foreach (var detection in ranked)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var box = new Rect(detection.X, detection.Y, detection.Width, detection.Height);
            lock (_lock)
            {
                if (IsDuplicate(box, cfg.PanelCaptureDedupeIou))
                {
                    continue;
                }
            }

            var cropBytes = BitmapImageHelpers.CropToPng(
                frame,
                (int)detection.X,
                (int)detection.Y,
                (int)Math.Max(8, detection.Width),
                (int)Math.Max(8, detection.Height));

            var originalName = $"panel_{stamp}_{index++}.png";
            var stored = _services.Images.SaveAssetImage(cropBytes, ".png");
            var assetId = _services.Database.InsertAsset(datasetId, stored, originalName, "rtmp_panel");

            if (cfg.AutoRunInspectionOnImport)
            {
                enqueuedIds.Add(assetId);
            }

            lock (_lock)
            {
                _recentBoxes.Add((box, Environment.TickCount64));
            }

            savedNames.Add(originalName);
            savedAssetIds.Add(assetId);
        }

        if (enqueuedIds.Count > 0)
        {
            _services.InspectionQueue.EnqueueMany(enqueuedIds);
        }

        return new CaptureBatchResult(savedNames.Count, savedNames, savedAssetIds);
    }

    private void PruneRecentBoxes(long maxAgeMs)
    {
        var cutoff = Environment.TickCount64 - maxAgeMs;
        _recentBoxes.RemoveAll(entry => entry.SavedAtMs < cutoff);
    }

    private bool IsDuplicate(Rect box, float iouThreshold)
    {
        foreach (var (recent, _) in _recentBoxes)
        {
            if (IoU(box, recent) >= iouThreshold)
            {
                return true;
            }
        }

        return false;
    }

    private static float IoU(Rect a, Rect b)
    {
        var x1 = Math.Max(a.X, b.X);
        var y1 = Math.Max(a.Y, b.Y);
        var x2 = Math.Min(a.X + a.Width, b.X + b.Width);
        var y2 = Math.Min(a.Y + a.Height, b.Y + b.Height);
        var inter = Math.Max(0, x2 - x1) * Math.Max(0, y2 - y1);
        var union = a.Width * a.Height + b.Width * b.Height - inter;
        return union <= 0 ? 0 : (float)(inter / union);
    }

    private readonly record struct Rect(double X, double Y, double Width, double Height);
}
