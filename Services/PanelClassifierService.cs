using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SunScout.Desktop.Models;
using System.Runtime.InteropServices;

namespace SunScout.Desktop.Services;

/// <summary>
/// EfficientNetB0 solar panel classifier via ONNX Runtime.
/// Matches the mobile app: input [1,3,224,224] CHW ImageNet-normalized, output logits x6.
/// </summary>
public sealed class PanelClassifierService : IDisposable
{
    private const int InputSize = 224;
    private const string InputName = "input";
    private const string OutputName = "logits";

    private static readonly float[] ImageMean = [0.485f, 0.456f, 0.406f];
    private static readonly float[] ImageStd = [0.229f, 0.224f, 0.225f];

    public static IReadOnlyList<string> CategoryLabels { get; } =
    [
        "Bird-drop",
        "Clean",
        "Dusty",
        "Electrical-damage",
        "Physical-Damage",
        "Snow-Covered",
    ];

    private InferenceSession? _session;
    private readonly object _lock = new();
    private string? _loadedPath;

    public bool IsLoaded => _session != null;
    public string? LoadError { get; private set; }

    public void EnsureLoaded(string? configuredPath = null)
    {
        if (_session != null && (configuredPath == null || configuredPath == _loadedPath))
        {
            return;
        }

        lock (_lock)
        {
            if (_session != null && (configuredPath == null || configuredPath == _loadedPath))
            {
                return;
            }

            _session?.Dispose();
            _session = null;

            try
            {
                var modelPath = AppPaths.ResolveModelPath(configuredPath ?? "assets/models/best_model.onnx");
                if (!File.Exists(modelPath))
                {
                    throw new FileNotFoundException(
                        $"Model not found at {modelPath}. Copy or symlink best_model.onnx into assets/models.");
                }

                _session = new InferenceSession(modelPath);
                _loadedPath = configuredPath ?? "assets/models/best_model.onnx";
                LoadError = null;
            }
            catch (Exception ex)
            {
                LoadError = ex.Message;
                throw;
            }
        }
    }

    public ClassificationResult ClassifyFile(string path)
    {
        EnsureLoaded();
        using var bitmap = new Bitmap(path);
        using var wb = CopyToWriteableBitmap(bitmap);
        return ClassifyBitmap(wb);
    }

    public ClassificationResult ClassifyBytes(ReadOnlySpan<byte> encodedImage)
    {
        EnsureLoaded();
        using var stream = new MemoryStream(encodedImage.ToArray());
        using var bitmap = new Bitmap(stream);
        using var wb = CopyToWriteableBitmap(bitmap);
        return ClassifyBitmap(wb);
    }

    public ClassificationResult ClassifyBitmap(WriteableBitmap bitmap) =>
        ClassifyRegion(bitmap, 0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height);

    public ClassificationResult ClassifyRegion(WriteableBitmap bitmap, int x, int y, int width, int height)
    {
        EnsureLoaded();
        using var locked = bitmap.Lock();
        var srcW = bitmap.PixelSize.Width;
        var srcH = bitmap.PixelSize.Height;
        x = Math.Clamp(x, 0, Math.Max(0, srcW - 1));
        y = Math.Clamp(y, 0, Math.Max(0, srcH - 1));
        width = Math.Clamp(width, 1, srcW - x);
        height = Math.Clamp(height, 1, srcH - y);

        var inputData = PreprocessBgraRegion(
            locked.Address,
            srcW,
            srcH,
            locked.RowBytes,
            x,
            y,
            width,
            height);
        return RunInference(inputData);
    }

    private static WriteableBitmap CopyToWriteableBitmap(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var wb = new WriteableBitmap(size, bitmap.Dpi, PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var locked = wb.Lock())
        {
            var rect = new PixelRect(0, 0, size.Width, size.Height);
            var bufferSize = locked.RowBytes * size.Height;
            bitmap.CopyPixels(rect, locked.Address, bufferSize, locked.RowBytes);
        }

        return wb;
    }

    private ClassificationResult RunInference(float[] inputData)
    {
        var session = _session ?? throw new InvalidOperationException("Model not loaded");
        var inputTensor = new DenseTensor<float>(inputData, [1, 3, InputSize, InputSize]);
        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor(InputName, inputTensor),
        };

        using var results = session.Run(inputs);
        var output = results.First(v => v.Name == OutputName).AsEnumerable<float>().ToArray();
        var probabilities = Softmax(output);

        var maxIndex = 0;
        var maxProb = probabilities[0];
        for (var i = 1; i < probabilities.Length; i++)
        {
            if (probabilities[i] > maxProb)
            {
                maxProb = probabilities[i];
                maxIndex = i;
            }
        }

        var scores = CategoryLabels
            .Select((label, i) => (label, probabilities[i]))
            .OrderByDescending(x => x.Item2)
            .ToList();

        return new ClassificationResult
        {
            Category = CategoryLabels[maxIndex],
            Confidence = maxProb,
            AllScores = scores,
        };
    }

    private static float[] PreprocessBgra(nint src, int srcW, int srcH, int srcStride)
    {
        var scaleX = srcW / (float)InputSize;
        var scaleY = srcH / (float)InputSize;
        var data = new float[3 * InputSize * InputSize];

        for (var dstY = 0; dstY < InputSize; dstY++)
        {
            var srcYf = (dstY + 0.5f) * scaleY - 0.5f;
            var y0 = Math.Clamp((int)Math.Floor(srcYf), 0, srcH - 1);
            var y1 = Math.Clamp(y0 + 1, 0, srcH - 1);
            var fy = srcYf - y0;

            for (var dstX = 0; dstX < InputSize; dstX++)
            {
                var srcXf = (dstX + 0.5f) * scaleX - 0.5f;
                var x0 = Math.Clamp((int)Math.Floor(srcXf), 0, srcW - 1);
                var x1 = Math.Clamp(x0 + 1, 0, srcW - 1);
                var fx = srcXf - x0;

                SampleBgra(src, srcStride, x0, y0, out var r00, out var g00, out var b00);
                SampleBgra(src, srcStride, x1, y0, out var r10, out var g10, out var b10);
                SampleBgra(src, srcStride, x0, y1, out var r01, out var g01, out var b01);
                SampleBgra(src, srcStride, x1, y1, out var r11, out var g11, out var b11);

                var w00 = (1 - fx) * (1 - fy);
                var w10 = fx * (1 - fy);
                var w01 = (1 - fx) * fy;
                var w11 = fx * fy;

                var r = r00 * w00 + r10 * w10 + r01 * w01 + r11 * w11;
                var g = g00 * w00 + g10 * w10 + g01 * w01 + g11 * w11;
                var b = b00 * w00 + b10 * w10 + b01 * w01 + b11 * w11;

                var pixelIdx = dstY * InputSize + dstX;
                data[0 * InputSize * InputSize + pixelIdx] = ((r / 255f) - ImageMean[0]) / ImageStd[0];
                data[1 * InputSize * InputSize + pixelIdx] = ((g / 255f) - ImageMean[1]) / ImageStd[1];
                data[2 * InputSize * InputSize + pixelIdx] = ((b / 255f) - ImageMean[2]) / ImageStd[2];
            }
        }

        return data;
    }

    private static float[] PreprocessBgraRegion(
        nint src,
        int srcW,
        int srcH,
        int srcStride,
        int regionX,
        int regionY,
        int regionW,
        int regionH)
    {
        var scaleX = regionW / (float)InputSize;
        var scaleY = regionH / (float)InputSize;
        var data = new float[3 * InputSize * InputSize];

        for (var dstY = 0; dstY < InputSize; dstY++)
        {
            var srcYf = regionY + (dstY + 0.5f) * scaleY - 0.5f;
            var y0 = Math.Clamp((int)Math.Floor(srcYf), 0, srcH - 1);
            var y1 = Math.Clamp(y0 + 1, 0, srcH - 1);
            var fy = srcYf - y0;

            for (var dstX = 0; dstX < InputSize; dstX++)
            {
                var srcXf = regionX + (dstX + 0.5f) * scaleX - 0.5f;
                var x0 = Math.Clamp((int)Math.Floor(srcXf), 0, srcW - 1);
                var x1 = Math.Clamp(x0 + 1, 0, srcW - 1);
                var fx = srcXf - x0;

                SampleBgra(src, srcStride, x0, y0, out var r00, out var g00, out var b00);
                SampleBgra(src, srcStride, x1, y0, out var r10, out var g10, out var b10);
                SampleBgra(src, srcStride, x0, y1, out var r01, out var g01, out var b01);
                SampleBgra(src, srcStride, x1, y1, out var r11, out var g11, out var b11);

                var w00 = (1 - fx) * (1 - fy);
                var w10 = fx * (1 - fy);
                var w01 = (1 - fx) * fy;
                var w11 = fx * fy;

                var r = r00 * w00 + r10 * w10 + r01 * w01 + r11 * w11;
                var g = g00 * w00 + g10 * w10 + g01 * w01 + g11 * w11;
                var b = b00 * w00 + b10 * w10 + b01 * w01 + b11 * w11;

                var pixelIdx = dstY * InputSize + dstX;
                data[0 * InputSize * InputSize + pixelIdx] = ((r / 255f) - ImageMean[0]) / ImageStd[0];
                data[1 * InputSize * InputSize + pixelIdx] = ((g / 255f) - ImageMean[1]) / ImageStd[1];
                data[2 * InputSize * InputSize + pixelIdx] = ((b / 255f) - ImageMean[2]) / ImageStd[2];
            }
        }

        return data;
    }

    private static void SampleBgra(nint src, int stride, int x, int y, out float r, out float g, out float b)
    {
        var offset = y * stride + x * 4;
        b = Marshal.ReadByte(src, offset);
        g = Marshal.ReadByte(src, offset + 1);
        r = Marshal.ReadByte(src, offset + 2);
    }

    private static float[] Softmax(IReadOnlyList<float> logits)
    {
        var max = logits.Max();
        var exps = logits.Select(x => MathF.Exp(x - max)).ToArray();
        var sum = exps.Sum();
        return exps.Select(x => x / sum).ToArray();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _session?.Dispose();
            _session = null;
        }
    }
}
