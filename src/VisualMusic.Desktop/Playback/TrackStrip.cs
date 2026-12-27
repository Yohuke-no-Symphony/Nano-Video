using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using VisualMusic.Desktop.Timeline;
using VisualMusic.Rendering.Effects;

namespace VisualMusic.Desktop.Playback;

internal sealed class TrackStrip(PlaybackViewModel model, double length, double offset, float[] waveform, MarchScore? midi,
    double sourceStart = 0, double animationStart = 0) : Control
{
    private static readonly Pen wave = new(Brush.Parse("#76B7D7"));
    private static readonly Pen notes = new(Brush.Parse("#CCAFEB"), 1.5);
    private static readonly Pen bar = new(Brush.Parse("#433B55"));
    private static readonly IBrush audioFill = Brush.Parse("#1C2A34");
    private static readonly IBrush scoreFill = Brush.Parse("#292434");
    private double? origin;
    private double shift;
    private readonly int low = midi?.Notes.MinBy(note => note.Pitch)?.Pitch ?? 0;
    private readonly int high = midi?.Notes.MaxBy(note => note.Pitch)?.Pitch ?? 127;

    public event Action<double>? Moved;
    public event Action<double?>? OffsetPreview;

    public override void Render(DrawingContext context)
    {
        var range = model.Range;
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        if (range.Span <= 0 || Bounds.Width <= 0)
        {
            return;
        }
        var start = offset + shift - sourceStart;
        var end = midi is null ? start + length : midi.DurationSeconds + shift - animationStart;
        var left = Math.Max(0, range.Pixel(start, Bounds.Width));
        var right = Math.Min(Bounds.Width, range.Pixel(end, Bounds.Width));
        if (right > left)
        {
            context.FillRectangle(midi is null ? audioFill : scoreFill, new(left, 0, right - left, Bounds.Height));
        }
        if (midi is null)
        {
            AudioTimeline.DrawWaveform(context, range, Bounds.Size, waveform, start, length, wave);
            return;
        }
        var last = double.NegativeInfinity;
        foreach (var marker in midi.Bars)
        {
            var x = range.Pixel(marker + shift - animationStart, Bounds.Width);
            if (x >= 0 && x <= Bounds.Width && x - last >= 8)
            {
                context.DrawLine(bar, new(x, 0), new(x, Bounds.Height));
                last = x;
            }
        }

        // 谱面时间已含素材偏移，拖动期间只追加本次位移。
        foreach (var note in midi.Notes)
        {
            if (note.End + shift - animationStart < range.Start || note.Start + shift - animationStart > range.Start + range.Span)
            {
                continue;
            }
            var y = 4 + (Bounds.Height - 8) * (high - note.Pitch + .5) / (high - low + 1);
            var x = range.Pixel(note.Start + shift - animationStart, Bounds.Width);
            var finish = range.Pixel(note.End + shift - animationStart, Bounds.Width);
            context.DrawLine(notes, new(x, y), new(Math.Max(x + 1, finish), y));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (model.Range.Duration > 0 && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            origin = e.GetPosition(this).X;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (origin is { } start)
        {
            var delta = e.GetPosition(this).X - start;
            shift = Math.Abs(delta) < 3 ? 0 : delta * model.Range.Span / Math.Max(1, Bounds.Width);
            OffsetPreview?.Invoke(offset + shift);
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (origin is null)
        {
            return;
        }
        var delta = shift;
        e.Pointer.Capture(null);
        if (delta != 0)
        {
            Moved?.Invoke(offset + delta);
        }
        else
        {
            model.Seek(model.Range.At(e.GetPosition(this).X / Math.Max(Bounds.Width, 1)));
        }
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        origin = null;
        shift = 0;
        OffsetPreview?.Invoke(null);
        InvalidateVisual();
        base.OnPointerCaptureLost(e);
    }
}
