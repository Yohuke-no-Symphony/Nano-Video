using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using VisualMusic.Core.Projects;

namespace VisualMusic.Desktop.Timeline;

internal sealed class PreviewHandles : Control
{
    private readonly PlaybackViewModel playback;
    private PreviewOutline? drag;
    private ClipTransform? pending;
    private Point pressed;
    private int handle;
    private Matrix view = Matrix.Identity;

    public PreviewHandles(PlaybackViewModel playback)
    {
        this.playback = playback;
        playback.Editor.LayoutChanged += InvalidateVisual;
        playback.Editor.SelectionChanged += InvalidateVisual;
        playback.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(playback.Position) or nameof(playback.Playing))
            {
                InvalidateVisual();
            }
        };
    }

    public void UpdateView(Matrix transform)
    {
        view = transform;
        InvalidateVisual();
    }

    private PreviewOutline? Outline => playback.Playing ? null : PreviewOutline.Resolve(playback.Editor, Bounds.Size, view);

    public override void Render(DrawingContext context)
    {
        if ((pending is null || drag is null ? Outline : drag with { Value = pending }) is not { } shape)
        {
            return;
        }
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        var handles = shape.Handles();
        for (var i = 0; i < 4; i++)
        {
            context.DrawLine(TimelinePaint.Active, handles[i], handles[(i + 1) % 4]);
            context.DrawRectangle(TimelinePaint.Text, TimelinePaint.Edge,
                new Rect(handles[i].X - 4, handles[i].Y - 4, 8, 8));
        }
        context.DrawLine(TimelinePaint.Active, (handles[0] + handles[1]) * .5, handles[4]);
        context.DrawEllipse(TimelinePaint.Accent, TimelinePaint.Edge, handles[4], 5, 5);
        context.DrawEllipse(null, TimelinePaint.Active, shape.Parent.Transform(shape.Pivot), 5, 5);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.ClickCount > 1 ||
            e.KeyModifiers.HasFlag(KeyModifiers.Alt) || Outline is not { } outline)
        {
            return;
        }
        pressed = e.GetPosition(this);
        handle = outline.Hit(pressed);
        if (handle >= 0)
        {
            drag = outline;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (drag is not null)
        {
            pending = drag.Drag(handle, pressed, e.GetPosition(this), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (drag is not { } source)
        {
            return;
        }
        var value = pending;
        e.Pointer.Capture(null);
        if (value is not null && source.Project == playback.Editor.Document && source.Value != value)
        {
            playback.Editor.Transform(source.Track, source.Clip, source.Value, value, source.Time);
        }
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        drag = null;
        pending = null;
        InvalidateVisual();
    }
}
