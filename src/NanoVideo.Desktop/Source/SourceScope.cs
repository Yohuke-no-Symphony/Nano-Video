using NanoVideo.Core.Projects;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Source;

internal sealed partial class SourceScope : Control, IDisposable
{
    private const double RULER = 19;
    private static readonly IBrush background = Brush.Parse("#1B1D20");
    private static readonly IBrush surface = Brush.Parse("#242629");
    private static readonly IBrush axisBadge = Brush.Parse("#CC242629");
    private readonly SourceScopeMarkers markers = new() { IsHitTestVisible = false };
    private SourcePlayer? player;
    private TimelineRange range;
    private SourceAudioPreview? audio;
    private Bitmap? spectrogram;
    private CancellationTokenSource? request;
    private bool spectrum;
    private bool queued;
    private int columns;
    private bool disposed;
    private double? panOrigin;
    private VideoTime panStart;

    public SourceScope()
    {
        ClipToBounds = true;
        LogicalChildren.Add(markers);
        VisualChildren.Add(markers);
    }

    public event Action<VideoTime>? SeekRequested;
    public event Action? ScrubCompleted;
    public event Action<VideoTime, VideoTime>? RangeRequested;
    public event Action<string>? Failed;

    internal bool IsLoading => queued || request != null;

    public void Show(SourcePlayer? player)
    {
        if (disposed || this.player == player)
        {
            return;
        }
        this.player = player;
        var duration = player?.DurationSeconds ?? 0;
        range = new(duration, 0, duration);
        markers.SetPlayhead(0, 0, duration);
        Refresh();
    }

    public void SetRange(VideoTime start, VideoTime end, bool spectrum)
    {
        if (disposed || player is null || !double.IsFinite(start) || !double.IsFinite(end))
        {
            return;
        }
        var duration = player.DurationSeconds;
        start = Math.Clamp(start, 0, duration);
        end = Math.Clamp(end, start, duration);
        var next = new TimelineRange(duration, start, end - start);
        if (next == range && this.spectrum == spectrum)
        {
            return;
        }
        range = next;
        this.spectrum = spectrum;
        Refresh();
    }

    public void SetPlayhead(VideoTime time, VideoTime start, VideoTime end) => markers.SetPlayhead(time, start, end);

    protected override Size MeasureOverride(Size availableSize)
    {
        markers.Measure(availableSize);
        return default;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        markers.Arrange(new Rect(finalSize));
        var width = (int)Math.Ceiling(finalSize.Width);
        if (width != columns)
        {
            columns = width;
            Refresh();
        }
        return finalSize;
    }

    private void Refresh()
    {
        request?.Cancel();
        audio = null;
        spectrogram?.Dispose();
        spectrogram = null;
        markers.SetRange(range, player?.Score);
        InvalidateVisual();
        if (!disposed && player is { HasAudio: true } && range.Span > 0 && columns > 0 && !queued)
        {
            queued = true;
            Dispatcher.UIThread.Post(ReadAudio, DispatcherPriority.Background);
        }
    }

    private async void ReadAudio()
    {
        queued = false;
        if (disposed || player is not { HasAudio: true } source || range.Span <= 0 || columns <= 0)
        {
            return;
        }
        using var stop = new CancellationTokenSource();
        request = stop;
        try
        {
            var data = await source.AnalyzeAsync(range.Start, range.Start + range.Span, columns, spectrum, stop.Token);
            stop.Token.ThrowIfCancellationRequested();
            if (data.Spectrum.Length > 0)
            {
                var pixels = await Task.Run(() => Colorize(data, stop.Token), stop.Token);
                stop.Token.ThrowIfCancellationRequested();
                spectrogram = CreateSpectrogram(pixels, data.Minimum.Length);
            }
            audio = data;
            InvalidateVisual();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            if (!stop.IsCancellationRequested)
            {
                Failed?.Invoke(error.Message);
            }
        }
        finally
        {
            if (request == stop)
            {
                request = null;
            }
        }
    }

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        context.FillRectangle(background, new(Bounds.Size));
        if (player is null || range.Span <= 0 || width <= 0 || Bounds.Height <= RULER)
        {
            return;
        }
        var content = new Rect(0, RULER, width, Bounds.Height - RULER);
        if (player.Performance is { } performance)
        {
            DrawMidi(context, content, performance);
        }
        else if (audio != null)
        {
            DrawAudio(context, content, audio, player.AudioOffsetSeconds);
        }
        else if (player.HasAudio)
        {
            context.DrawLine(TimelinePaint.Edge, new(0, content.Center.Y), new(width, content.Center.Y));
        }
        DrawRuler(context, width);
    }

    private void DrawRuler(DrawingContext context, double width)
    {
        context.FillRectangle(surface, new(0, 0, width, RULER));
        var step = TimelineRuler.Step(range, width);
        var begin = (long)Math.Floor(range.Start / step);
        var last = (long)Math.Floor((range.Start + range.Span) / step);
        var spacing = step * width / range.Span;
        var limit = width - markers.ReadoutWidth(width);
        for (var i = begin; i <= last; i++)
        {
            var x = range.Pixel(i * step, width);
            for (var j = 0; j < 5; j++)
            {
                var mark = Math.Floor(x + j * spacing / 5) + .5;
                context.DrawLine(TimelinePaint.Connector, new(mark, RULER - (j == 0 ? 9 : 4)), new(mark, RULER));
            }
            if (x >= 0 && x < limit)
            {
                var label = TimelineRange.Format(i * step, step < 1, step < .001);
                var available = Math.Min(limit - x - 7, spacing - 6);
                if (available >= label.Length * 6)
                {
                    TimelinePaint.Label(context, label, x + 4, 8, available, TimelinePaint.Muted, 10);
                }
            }
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (range.Span <= 0 || Bounds.Width <= 0)
        {
            return;
        }
        var horizontal = Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y);
        if (horizontal || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            var delta = horizontal ? e.Delta.X : e.Delta.Y;
            RequestRange(range.Start - delta * range.Span / 8, range.Span);
        }
        else
        {
            var anchor = Math.Clamp(e.GetPosition(this).X / Bounds.Width, 0, 1);
            var span = Math.Clamp(range.Span * Math.Pow(1.4, -e.Delta.Y), range.MinimumSpan, range.Duration);
            RequestRange(range.At(anchor) - anchor * span, span);
        }
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        var buttons = e.GetCurrentPoint(this).Properties;
        if (range.Span <= 0 || (!buttons.IsLeftButtonPressed && !buttons.IsMiddleButtonPressed))
        {
            return;
        }
        e.Pointer.Capture(this);
        if (buttons.IsMiddleButtonPressed || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            panOrigin = e.GetPosition(this).X;
            panStart = range.Start;
        }
        else
        {
            SeekRequested?.Invoke(range.At(e.GetPosition(this).X / Math.Max(1, Bounds.Width)));
        }
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (e.Pointer.Captured != this || range.Span <= 0)
        {
            return;
        }
        var width = Math.Max(1, Bounds.Width);
        var x = e.GetPosition(this).X;
        if (panOrigin is { } origin)
        {
            RequestRange(panStart + (origin - x) * range.Span / width, range.Span);
        }
        else
        {
            SeekRequested?.Invoke(range.At(x / width));
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.Pointer.Captured == this)
        {
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (panOrigin is null)
        {
            ScrubCompleted?.Invoke();
        }
        panOrigin = null;
        base.OnPointerCaptureLost(e);
    }

    private void RequestRange(VideoTime start, double span)
    {
        var position = Math.Clamp(start, 0, range.Duration - span);
        RangeRequested?.Invoke(position, Math.Min(range.Duration, position + span));
    }

    public void Dispose()
    {
        if (!disposed)
        {
            Show(null);
            disposed = true;
        }
    }
}
