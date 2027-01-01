using NanoVideo.Core.Projects;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using NanoVideo.Desktop.Timeline;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Source;

internal sealed partial class SourceScope : Control, IDisposable
{
    private const double RULER = 19;
    private static IBrush BackgroundBrush => WorkbenchTheme.Brush("WorkbenchBackground");
    private static IBrush SurfaceBrush => WorkbenchTheme.Brush("WorkbenchSurface");
    private static IBrush AxisBadgeBrush => WorkbenchTheme.Brush("WorkbenchSurface");
    private readonly SourceScopeMarkers markers = new() { IsHitTestVisible = false };
    private SourcePlayer? player;
    private TimelineRange range;
    private SourceAudioPreview? audio;
    private Bitmap? spectrogram;
    private SpectrumGradient? palette;
    private CancellationTokenSource? request;
    private bool spectrum;
    private bool queued;
    private int columns;
    private bool disposed;
    private string? analysisError;
    private IPointer? scrubber;

    public SourceScope()
    {
        ClipToBounds = true;
        WorkbenchTheme.Watch(this, RefreshPalette);
        WorkbenchTheme.Watch(markers);
        LogicalChildren.Add(markers);
        VisualChildren.Add(markers);
        ViewportPan.Attach(this, _ =>
        {
            if (range.Span <= 0 || scrubber is not null)
            {
                return null;
            }
            var initial = range;
            return delta => RequestRange(initial.PanPixels(delta.X, Bounds.Width).Start, initial.Span);
        });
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
        analysisError = null;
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

    private void RefreshPalette()
    {
        var current = WorkbenchTheme.Spectrum;
        if (!disposed && audio is { Spectrum.Length: > 0 } data && palette != current)
        {
            var pixels = Colorize(data, current, CancellationToken.None);
            var next = CreateSpectrogram(pixels, data.Minimum.Length);
            spectrogram?.Dispose();
            spectrogram = next;
            palette = current;
        }
        InvalidateVisual();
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
                SpectrumGradient gradient;
                uint[] pixels;
                do
                {
                    gradient = WorkbenchTheme.Spectrum;
                    pixels = await Task.Run(() => Colorize(data, gradient, stop.Token), stop.Token);
                    stop.Token.ThrowIfCancellationRequested();
                } while (gradient != WorkbenchTheme.Spectrum);
                spectrogram = CreateSpectrogram(pixels, data.Minimum.Length);
                palette = gradient;
            }
            audio = data;
            analysisError = null;
            InvalidateVisual();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
        }
        catch (Exception error)
        {
            if (!stop.IsCancellationRequested && analysisError != error.Message)
            {
                analysisError = error.Message;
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
        context.FillRectangle(BackgroundBrush, new(Bounds.Size));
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
        context.FillRectangle(SurfaceBrush, new(0, 0, width, RULER));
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
        if (range.Span <= 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        scrubber = e.Pointer;
        scrubber.Capture(this);
        SeekRequested?.Invoke(range.At(e.GetPosition(this).X / Math.Max(1, Bounds.Width)));
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (scrubber != e.Pointer || range.Span <= 0)
        {
            return;
        }
        SeekRequested?.Invoke(range.At(e.GetPosition(this).X / Math.Max(1, Bounds.Width)));
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (scrubber == e.Pointer)
        {
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        if (scrubber == e.Pointer)
        {
            scrubber = null;
            ScrubCompleted?.Invoke();
        }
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
