using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SunScout.Desktop.Models;
using System.Runtime.InteropServices;

namespace SunScout.Desktop.Services;

public sealed class YoloPanelDetectorService : IDisposable
{
    private const int InputSize = 640;
    private const int NumClasses = 7;
    private const int NumMaskCoeffs = 32;
    private const int BoxOffset = 0;
    private const int ClassOffset = 4;

    public static IReadOnlyList<string> ClassNames { get; } =
    [
        "Bird-drop",
        "Defective",
        "Dusty",
        "Electrical-Damage",
        "Non-Defective",
        "Physical-Damage",
        "Snow",
    ];

    private InferenceSession? _session;
    private readonly object _lock = new();
    private string? _modelPath;

    public bool IsLoaded => _session != null;
    public string? LoadError { get; private set; }

    public void EnsureLoaded(string? configuredPath = null)
    {
        if (_session != null)
        {
            return;
        }

        lock (_lock)
        {
            if (_session != null)
            {
                return;
            }

            try
            {
                _modelPath = AppPaths.ResolveModelPath(configuredPath ?? "assets/models/best.onnx");
                if (!File.Exists(_modelPath))
                {
                    throw new FileNotFoundException($"YOLO model not found at {_modelPath}");
                }

                _session = new InferenceSession(_modelPath);
                LoadError = null;
            }
            catch (Exception ex)
            {
                LoadError = ex.Message;
                throw;
            }
        }
    }

    public IReadOnlyList<PanelDetectionResult> DetectFile(
        string path,
        float confidenceThreshold = 0.35f,
        float iouThreshold = 0.45f)
    {
        using var bitmap = new Bitmap(path);
        using var wb = CopyToWriteableBitmap(bitmap);
        return DetectBitmap(wb, confidenceThreshold, iouThreshold);
    }

    public IReadOnlyList<PanelDetectionResult> DetectBitmap(
        WriteableBitmap bitmap,
        float confidenceThreshold = 0.35f,
        float iouThreshold = 0.45f)
    {
        EnsureLoaded();
        using var locked = bitmap.Lock();
        var srcW = bitmap.PixelSize.Width;
        var srcH = bitmap.PixelSize.Height;
        var (input, scale, padX, padY) = Preprocess(
            locked.Address,
            srcW,
            srcH,
            locked.RowBytes);

        var session = _session ?? throw new InvalidOperationException("YOLO model not loaded.");
        var inputTensor = new DenseTensor<float>(input, [1, 3, InputSize, InputSize]);
        using var results = session.Run([NamedOnnxValue.CreateFromTensor("images", inputTensor)]);
        var output0 = results.First(v => v.Name == "output0").AsTensor<float>().ToArray();
        return DecodeDetections(output0, srcW, srcH, scale, padX, padY, confidenceThreshold, iouThreshold);
    }

    private static List<PanelDetectionResult> DecodeDetections(
        float[] output0,
        int srcW,
        int srcH,
        float scale,
        float padX,
        float padY,
        float confidenceThreshold,
        float iouThreshold)
    {
        const int numPredictions = 8400;
        var candidates = new List<(Rect Box, int ClassId, float Score)>();

        for (var i = 0; i < numPredictions; i++)
        {
            var bestClass = 0;
            var bestScore = 0f;
            for (var c = 0; c < NumClasses; c++)
            {
                var score = Sigmoid(output0[(ClassOffset + c) * numPredictions + i]);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestClass = c;
                }
            }

            if (bestScore < confidenceThreshold)
            {
                continue;
            }

            var cx = output0[(BoxOffset + 0) * numPredictions + i];
            var cy = output0[(BoxOffset + 1) * numPredictions + i];
            var w = output0[(BoxOffset + 2) * numPredictions + i];
            var h = output0[(BoxOffset + 3) * numPredictions + i];

            var x1 = (cx - w / 2f - padX) / scale;
            var y1 = (cy - h / 2f - padY) / scale;
            var x2 = (cx + w / 2f - padX) / scale;
            var y2 = (cy + h / 2f - padY) / scale;

            x1 = Math.Clamp(x1, 0, srcW - 1);
            y1 = Math.Clamp(y1, 0, srcH - 1);
            x2 = Math.Clamp(x2, x1 + 1, srcW);
            y2 = Math.Clamp(y2, y1 + 1, srcH);

            candidates.Add((new Rect(x1, y1, x2 - x1, y2 - y1), bestClass, bestScore));
        }

        var kept = NonMaxSuppression(candidates, iouThreshold);
        return kept.Select(k => new PanelDetectionResult
        {
            DetectorClass = ClassNames[k.ClassId],
            DetectorConfidence = k.Score,
            X = (float)k.Box.X,
            Y = (float)k.Box.Y,
            Width = (float)k.Box.Width,
            Height = (float)k.Box.Height,
        }).ToList();
    }

    private static List<(Rect Box, int ClassId, float Score)> NonMaxSuppression(
        List<(Rect Box, int ClassId, float Score)> candidates,
        float iouThreshold)
    {
        var ordered = candidates.OrderByDescending(c => c.Score).ToList();
        var kept = new List<(Rect Box, int ClassId, float Score)>();

        while (ordered.Count > 0)
        {
            var current = ordered[0];
            kept.Add(current);
            ordered.RemoveAt(0);
            ordered.RemoveAll(other => IoU(current.Box, other.Box) > iouThreshold);
        }

        return kept;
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

    private static (float[] Data, float Scale, float PadX, float PadY) Preprocess(
        nint src,
        int srcW,
        int srcH,
        int srcStride)
    {
        var scale = Math.Min(InputSize / (float)srcW, InputSize / (float)srcH);
        var newW = (int)Math.Round(srcW * scale);
        var newH = (int)Math.Round(srcH * scale);
        var padX = (InputSize - newW) / 2f;
        var padY = (InputSize - newH) / 2f;
        var data = new float[3 * InputSize * InputSize];

        for (var y = 0; y < InputSize; y++)
        {
            for (var x = 0; x < InputSize; x++)
            {
                var srcX = (x - padX) / scale;
                var srcY = (y - padY) / scale;
                SampleBgra(src, srcStride, srcW, srcH, srcX, srcY, out var r, out var g, out var b);
                var idx = y * InputSize + x;
                data[0 * InputSize * InputSize + idx] = r / 255f;
                data[1 * InputSize * InputSize + idx] = g / 255f;
                data[2 * InputSize * InputSize + idx] = b / 255f;
            }
        }

        return (data, scale, padX, padY);
    }

    private static void SampleBgra(
        nint src,
        int stride,
        int width,
        int height,
        float x,
        float y,
        out float r,
        out float g,
        out float b)
    {
        if (x < 0 || y < 0 || x >= width || y >= height)
        {
            r = g = b = 114f;
            return;
        }

        var x0 = Math.Clamp((int)Math.Floor(x), 0, width - 1);
        var y0 = Math.Clamp((int)Math.Floor(y), 0, height - 1);
        var offset = y0 * stride + x0 * 4;
        b = Marshal.ReadByte(src, offset);
        g = Marshal.ReadByte(src, offset + 1);
        r = Marshal.ReadByte(src, offset + 2);
    }

    private static float Sigmoid(float x) => 1f / (1f + MathF.Exp(-x));

    private static WriteableBitmap CopyToWriteableBitmap(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var wb = new WriteableBitmap(size, bitmap.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);
        using var locked = wb.Lock();
        bitmap.CopyPixels(
            new PixelRect(0, 0, size.Width, size.Height),
            locked.Address,
            locked.RowBytes * size.Height,
            locked.RowBytes);
        return wb;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _session?.Dispose();
            _session = null;
        }
    }

    private readonly record struct Rect(double X, double Y, double Width, double Height);
}
