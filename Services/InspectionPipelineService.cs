using Avalonia.Media.Imaging;
using SunScout.Desktop.Models;

namespace SunScout.Desktop.Services;

public sealed class InspectionPipelineService
{
    private readonly YoloPanelDetectorService _detector;
    private readonly PanelClassifierService _classifier;
    private readonly ConfigService _config;

    public InspectionPipelineService(
        YoloPanelDetectorService detector,
        PanelClassifierService classifier,
        ConfigService config)
    {
        _detector = detector;
        _classifier = classifier;
        _config = config;
    }

    public AssetInspectionResult InspectFile(string path)
    {
        using var bitmap = new Bitmap(path);
        using var wb = CopyToWriteableBitmap(bitmap);
        return InspectBitmap(wb);
    }

    /// <summary>Classify a saved panel crop without re-running YOLO.</summary>
    public AssetInspectionResult InspectCropFile(string path)
    {
        _classifier.EnsureLoaded(_config.Current.ClassifierModelPath);
        using var bitmap = new Bitmap(path);
        using var wb = CopyToWriteableBitmap(bitmap);
        var classification = _classifier.ClassifyBitmap(wb);
        var w = (float)wb.PixelSize.Width;
        var h = (float)wb.PixelSize.Height;

        return new AssetInspectionResult
        {
            PredictedLabel = classification.Category,
            PredictedConfidence = classification.Confidence,
            WholeImageClassification = classification,
            Panels =
            [
                new PanelDetectionResult
                {
                    DetectorClass = "Panel",
                    DetectorConfidence = 1f,
                    X = 0,
                    Y = 0,
                    Width = w,
                    Height = h,
                    FaultLabel = classification.Category,
                    FaultConfidence = classification.Confidence,
                },
            ],
        };
    }

    public AssetInspectionResult InspectBitmap(WriteableBitmap bitmap)
    {
        _classifier.EnsureLoaded(_config.Current.ClassifierModelPath);
        var cfg = _config.Current;

        if (!cfg.UseDetectorBeforeClassify)
        {
            var whole = _classifier.ClassifyBitmap(bitmap);
            return new AssetInspectionResult
            {
                PredictedLabel = whole.Category,
                PredictedConfidence = whole.Confidence,
                WholeImageClassification = whole,
                Panels = [],
            };
        }

        _detector.EnsureLoaded(cfg.DetectorModelPath);
        var detections = _detector.DetectBitmap(bitmap, cfg.DetectorConfidence, cfg.DetectorIou);
        if (detections.Count == 0)
        {
            var fallback = _classifier.ClassifyBitmap(bitmap);
            return new AssetInspectionResult
            {
                PredictedLabel = fallback.Category,
                PredictedConfidence = fallback.Confidence,
                WholeImageClassification = fallback,
                Panels = [],
            };
        }

        var panels = new List<PanelDetectionResult>();
        ClassificationResult? worst = null;

        foreach (var detection in detections)
        {
            var cropResult = _classifier.ClassifyRegion(
                bitmap,
                (int)detection.X,
                (int)detection.Y,
                (int)Math.Max(8, detection.Width),
                (int)Math.Max(8, detection.Height));

            panels.Add(new PanelDetectionResult
            {
                DetectorClass = detection.DetectorClass,
                DetectorConfidence = detection.DetectorConfidence,
                X = detection.X,
                Y = detection.Y,
                Width = detection.Width,
                Height = detection.Height,
                FaultLabel = cropResult.Category,
                FaultConfidence = cropResult.Confidence,
            });

            if (worst == null ||
                (!CategoryColors.IsHealthy(cropResult.Category) &&
                 (CategoryColors.IsHealthy(worst.Category) || cropResult.Confidence > worst.Confidence)))
            {
                worst = cropResult;
            }
        }

        worst ??= _classifier.ClassifyBitmap(bitmap);
        return new AssetInspectionResult
        {
            PredictedLabel = worst.Category,
            PredictedConfidence = worst.Confidence,
            WholeImageClassification = worst,
            Panels = panels,
        };
    }

    private static WriteableBitmap CopyToWriteableBitmap(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var wb = new WriteableBitmap(size, bitmap.Dpi, Avalonia.Platform.PixelFormat.Bgra8888, Avalonia.Platform.AlphaFormat.Premul);
        using var locked = wb.Lock();
        bitmap.CopyPixels(
            new Avalonia.PixelRect(0, 0, size.Width, size.Height),
            locked.Address,
            locked.RowBytes * size.Height,
            locked.RowBytes);
        return wb;
    }
}
