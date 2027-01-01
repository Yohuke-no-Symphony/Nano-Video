using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal sealed class TextTimingLane : Control
{
    private const double RULER = 23;
    private static IBrush WaveformBackgroundBrush => WorkbenchTheme.Brush("WorkbenchBackground");
    private static readonly Cursor moveCursor = new(StandardCursorType.SizeAll);
    private static readonly Cursor edgeCursor = new(StandardCursorType.SizeWestEast);
    private IPointer? pointer;
    private double origin;
    private int index;
    private TimelineGesture gesture;
    private TextTimingViewModel? model;
    private TimelineAudioView? audio;
    private bool moved;

    public TextTimingLane()
    {
        WorkbenchTheme.Watch(this);
        Focusable = true;
        ClipToBounds = true;
        ViewportPan.Attach(this, _ =>
        {
            if (pointer is not null || model is null)
            {
                return null;
            }
            var viewport = model.Viewport;
            var initial = viewport.Range;
            return delta => viewport.Range = initial.PanPixels(delta.X, Bounds.Width);
        });
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
        DataContextChanged += (_, _) =>
        {
            if (this.IsAttachedToVisualTree())
            {
                Bind(DataContext as TextTimingViewModel);
            }
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Bind(DataContext as TextTimingViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Bind(null);
        base.OnDetachedFromVisualTree(e);
    }

    private void Bind(TextTimingViewModel? next)
    {
        if (model is not null)
        {
            Finish(false);
            model.PropertyChanged -= Changed;
            model.Viewport.PropertyChanged -= Changed;
            model.Playback.PropertyChanged -= Changed;
        }
        if (audio is not null)
        {
            audio.Refreshed -= InvalidateVisual;
        }
        model = next;
        audio = model?.Playback.Editor.AudioView;
        if (next is not null)
        {
            next.PropertyChanged += Changed;
            next.Viewport.PropertyChanged += Changed;
            next.Playback.PropertyChanged += Changed;
        }
        if (audio is not null)
        {
            audio.Refreshed += InvalidateVisual;
        }
        InvalidateVisual();
    }

    private void Changed(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not PlaybackViewModel || e.PropertyName == nameof(PlaybackViewModel.Position))
        {
            InvalidateVisual();
        }
    }

    private bool Waveform => model is { HasAudio: true, Viewport.ShowWaveform: true };

    public override void Render(DrawingContext context)
    {
        if (model is null || Bounds.Width < 1)
        {
            return;
        }
        var range = model.Viewport.Range;
        var width = Bounds.Width;
        var height = Bounds.Height;
        var palette = new WorkbenchPalette(this);
        var edge = new Pen(palette.Border);
        var highlight = new Pen(palette.Accent, 1.6);
        context.FillRectangle(palette.Background, new Rect(Bounds.Size));
        TimelineRuler.Draw(context, range, new(width, RULER));
        var top = RULER + 3;
        if (Waveform && audio is not null && (uint)model.Viewport.AudioTrack < (uint)model.AudioTracks.Length)
        {
            var track = model.AudioTracks[model.Viewport.AudioTrack];
            var view = new TimelineRange(model.Playback.Editor.End, model.TimelineSeconds(range.Start), range.Span / model.Clip.Speed);
            var h = (height - RULER) * .45;
            // Waveform tiles share the timeline's fixed high-contrast signal colors.
            context.FillRectangle(WaveformBackgroundBrush, new Rect(0, RULER, width, h + 3));
            using var wave = context.PushTransform(Matrix.CreateTranslation(0, top));
            using var clip = context.PushClip(new Rect(0, 0, width, h));
            foreach (var source in track.Clips)
            {
                if (source.HasSound && source.AssetId is { } asset && source.Start < view.At(1) && view.Start < source.End)
                {
                    audio.Draw(context, source, asset, view, width, h, TimelineAudioMode.Waveform);
                }
            }
            top += h + 3;
        }
        var bottom = height - 3;
        if (bottom <= top)
        {
            return;
        }
        var previous = 0d;
        foreach (var cue in model.Cues)
        {
            var left = range.Pixel(cue.StartSeconds, width);
            var right = range.Pixel(cue.EndSeconds, width);
            if (left > width)
            {
                break;
            }
            if (right < 0)
            {
                continue;
            }
            if (left - previous >= 50)
            {
                TimelinePaint.Label(context, UiLanguage.Get("PortCueGap"), previous + 5, (top + bottom) / 2,
                    left - previous - 8, palette.Muted, 10);
            }
            var active = model.IsSelected(cue);
            var rect = new Rect(left, top, Math.Max(1, right - left - 1), bottom - top);
            context.DrawRectangle(active ? palette.Selection : palette.Surface, active ? highlight : edge, rect, 3, 3);
            var x = Math.Max(0, left) + 6;
            TimelinePaint.Label(context, model.Content[cue.Start..cue.End], x, (top + bottom) / 2,
                Math.Min(width, right) - x - 4, active ? palette.Accent : palette.Text);
            if (active && rect.Width >= 12)
            {
                context.DrawLine(highlight, new(left + 3, top + 6), new(left + 3, bottom - 6));
                context.DrawLine(highlight, new(right - 4, top + 6), new(right - 4, bottom - 6));
            }
            previous = right;
        }
        var cursor = range.Pixel(model.Playhead, width);
        context.DrawLine(TimelinePaint.Playhead, new(cursor, 0), new(cursor, height));
        context.FillRectangle(TimelinePaint.Playhead.Brush!, new(cursor - 4, 0, 8, 4));
    }

    private (int Index, TimelineGesture Mode) Hit(Point point)
    {
        if (model is null || point.Y < RULER + (Waveform ? (Bounds.Height - RULER) * .45 : 0))
        {
            return (-1, TimelineGesture.None);
        }
        var range = model.Viewport.Range;
        for (var i = 0; i < model.Cues.Length; i++)
        {
            var cue = model.Cues[i];
            var left = range.Pixel(cue.StartSeconds, Bounds.Width);
            var right = range.Pixel(cue.EndSeconds, Bounds.Width);
            if (point.X >= left && point.X <= right)
            {
                var handle = Math.Min(6, (right - left) / 3);
                return (i, point.X < left + handle ? TimelineGesture.Left :
                    point.X > right - handle ? TimelineGesture.Right : TimelineGesture.Move);
            }
        }
        return (-1, TimelineGesture.None);
    }

    private double At(double x) => model!.Viewport.Range.At(x / Math.Max(1, Bounds.Width));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (model is null || pointer is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        Focus();
        var point = e.GetPosition(this);
        (index, gesture) = Hit(point);
        origin = point.X;
        moved = false;
        if (index < 0)
        {
            model.Playback.BeginScrub();
            model.Playback.Editor.Seek(model.TimelineSeconds(At(origin)));
        }
        else
        {
            var extend = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            if (extend || gesture != TimelineGesture.Move || !model.IsSelected(model.Cues[index]))
            {
                model.SelectCue(index, extend);
            }
        }
        pointer = e.Pointer;
        pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (model is null)
        {
            return;
        }
        var point = e.GetPosition(this);
        if (pointer != e.Pointer)
        {
            Cursor = Hit(point).Mode switch
            {
                TimelineGesture.Left or TimelineGesture.Right => edgeCursor,
                TimelineGesture.Move => moveCursor,
                _ => Cursor.Default
            };
            return;
        }
        moved |= Math.Abs(point.X - origin) > 1;
        if (gesture == TimelineGesture.None)
        {
            model.Playback.Editor.Seek(model.TimelineSeconds(At(point.X)));
        }
        else if (moved)
        {
            model.PreviewDrag(index, gesture, At(point.X) - At(origin), 6 * model.Viewport.Range.Span / Bounds.Width);
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (pointer == e.Pointer)
        {
            if (!moved && index >= 0 && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
            {
                model!.SelectCue(index, false);
            }
            Finish(true);
            e.Handled = true;
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => Finish(false);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && pointer is not null)
        {
            Finish(false);
            e.Handled = true;
        }
    }

    private void Finish(bool commit)
    {
        if (pointer is not { } active)
        {
            return;
        }
        pointer = null;
        active.Capture(null);
        if (gesture == TimelineGesture.None)
        {
            model!.Playback.EndScrub();
        }
        else if (moved)
        {
            model!.FinishDrag(commit);
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        if (model is null || pointer is not null)
        {
            return;
        }
        var viewport = model.Viewport;
        if (Math.Abs(e.Delta.X) > Math.Abs(e.Delta.Y) || e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            viewport.Range = viewport.Range.Pan(-(e.Delta.X != 0 ? e.Delta.X : e.Delta.Y) * viewport.Range.Span / 8);
        }
        else
        {
            model.Zoom(Math.Pow(1.25, e.Delta.Y), At(e.GetPosition(this).X));
        }
        e.Handled = true;
    }
}
