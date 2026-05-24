using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SunScout.Desktop.Models;

namespace SunScout.Desktop.Controls;

public sealed class VideoDetectionOverlay : Control
{
    public static readonly StyledProperty<IImage?> FrameProperty =
        AvaloniaProperty.Register<VideoDetectionOverlay, IImage?>(nameof(Frame));

    public static readonly StyledProperty<IReadOnlyList<OverlayDetection>?> DetectionsProperty =
        AvaloniaProperty.Register<VideoDetectionOverlay, IReadOnlyList<OverlayDetection>?>(nameof(Detections));

    static VideoDetectionOverlay()
    {
        AffectsRender<VideoDetectionOverlay>(FrameProperty, DetectionsProperty);
        ClipToBoundsProperty.OverrideDefaultValue<VideoDetectionOverlay>(true);
    }

    protected override Size MeasureOverride(Size availableSize) => availableSize;

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        return finalSize;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == FrameProperty || change.Property == DetectionsProperty)
        {
            InvalidateVisual();
        }
    }

    public IImage? Frame
    {
        get => GetValue(FrameProperty);
        set => SetValue(FrameProperty, value);
    }

    public IReadOnlyList<OverlayDetection>? Detections
    {
        get => GetValue(DetectionsProperty);
        set => SetValue(DetectionsProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var frame = Frame;
        if (frame == null)
        {
            return;
        }

        var bounds = Bounds;
        if (bounds.Width <= 0 || bounds.Height <= 0)
        {
            return;
        }

        var frameSize = frame.Size;
        if (frameSize.Width <= 0 || frameSize.Height <= 0)
        {
            return;
        }

        var scale = Math.Min(bounds.Width / frameSize.Width, bounds.Height / frameSize.Height);
        var drawW = frameSize.Width * scale;
        var drawH = frameSize.Height * scale;
        var offsetX = (bounds.Width - drawW) / 2;
        var offsetY = (bounds.Height - drawH) / 2;
        var dest = new Rect(offsetX, offsetY, drawW, drawH);

        context.DrawImage(frame, dest);

        var detections = Detections;
        if (detections == null || detections.Count == 0)
        {
            return;
        }

        var typeface = new Typeface(FontFamily.Default);
        foreach (var detection in detections)
        {
            var box = new Rect(
                offsetX + detection.X * drawW,
                offsetY + detection.Y * drawH,
                detection.Width * drawW,
                detection.Height * drawH);

            var color = Brush.Parse(detection.Color);
            var pen = new Pen(color, 2.5);
            context.DrawRectangle(null, pen, box);

            var labelBg = new SolidColorBrush(Color.FromArgb(200, 15, 21, 36));
            var formatted = new FormattedText(
                detection.Label,
                System.Globalization.CultureInfo.CurrentCulture,
                FlowDirection.LeftToRight,
                typeface,
                11,
                Brushes.White);
            var labelRect = new Rect(box.X, Math.Max(0, box.Y - formatted.Height - 4), formatted.Width + 8, formatted.Height + 4);
            context.FillRectangle(labelBg, labelRect);
            context.DrawText(formatted, labelRect.TopLeft + new Point(4, 2));
        }
    }
}
