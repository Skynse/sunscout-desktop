using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using System.Runtime.InteropServices;

namespace SunScout.Desktop.Services;

internal static class BitmapImageHelpers
{
    public static WriteableBitmap Clone(WriteableBitmap source)
    {
        var size = source.PixelSize;
        var clone = new WriteableBitmap(
            size,
            source.Dpi,
            PixelFormat.Bgra8888,
            AlphaFormat.Premul);

        using var srcLock = source.Lock();
        using var dstLock = clone.Lock();
        var bytes = srcLock.RowBytes * size.Height;
        CopyMemory(dstLock.Address, srcLock.Address, bytes);
        return clone;
    }

    public static (Bitmap Thumbnail, Bitmap Preview) LoadScaledPair(string path, int thumbSize, int previewSize)
    {
        using var source = new Bitmap(path);
        return (ScaleBitmap(source, thumbSize), ScaleBitmap(source, previewSize));
    }

    public static Bitmap ScaleBitmap(Bitmap source, int maxEdge)
    {
        var size = source.PixelSize;
        if (size.Width <= 0 || size.Height <= 0)
        {
            return new RenderTargetBitmap(new PixelSize(1, 1), source.Dpi);
        }

        var scale = maxEdge / (float)Math.Max(size.Width, size.Height);
        var targetW = Math.Max(1, (int)Math.Round(size.Width * Math.Min(scale, 1f)));
        var targetH = Math.Max(1, (int)Math.Round(size.Height * Math.Min(scale, 1f)));
        var target = new RenderTargetBitmap(new PixelSize(targetW, targetH), source.Dpi);
        using (var ctx = target.CreateDrawingContext())
        {
            ctx.DrawImage(source, new Rect(0, 0, targetW, targetH));
        }

        return target;
    }

    public static byte[] CropToPng(WriteableBitmap source, int x, int y, int width, int height)
    {
        var srcW = source.PixelSize.Width;
        var srcH = source.PixelSize.Height;
        x = Math.Clamp(x, 0, Math.Max(0, srcW - 1));
        y = Math.Clamp(y, 0, Math.Max(0, srcH - 1));
        width = Math.Clamp(width, 1, srcW - x);
        height = Math.Clamp(height, 1, srcH - y);

        var crop = new WriteableBitmap(
            new PixelSize(width, height),
            source.Dpi,
            PixelFormat.Bgra8888,
            AlphaFormat.Premul);

        using var srcLock = source.Lock();
        using var dstLock = crop.Lock();
        for (var row = 0; row < height; row++)
        {
            var srcOffset = (y + row) * srcLock.RowBytes + x * 4;
            var dstOffset = row * dstLock.RowBytes;
            CopyMemory(dstLock.Address + dstOffset, srcLock.Address + srcOffset, width * 4);
        }

        using var ms = new MemoryStream();
        crop.Save(ms);
        return ms.ToArray();
    }

    private static void CopyMemory(nint destination, nint source, int length)
    {
        var buffer = new byte[length];
        Marshal.Copy(source, buffer, 0, length);
        Marshal.Copy(buffer, 0, destination, length);
    }
}
