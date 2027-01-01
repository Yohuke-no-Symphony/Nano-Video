using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Timeline;

internal sealed class PreviewHandles : Control
{
    private readonly PlaybackViewModel playback;
    private PreviewOutline? drag;
    private ClipTransform? pending;
    private Point pressed;
    private int handle;
    private Matrix view = Matrix.Identity;
    private PathHandles? path;
    private RigHandles? rig;
    private string? rigKey;
    private PropertyValue? rigValue;
    private int vertex = -1;
    private bool previewQueued;
    private bool previewed;
    private IPointer? pointer;

    public event Action<Clip>? EditText;

    public PreviewHandles(PlaybackViewModel playback)
    {
        this.playback = playback;
        Focusable = true;
        playback.Editor.InteractionCanceled += Cancel;
        DetachedFromVisualTree += (_, _) => Cancel();
        playback.Editor.LayoutChanged += InvalidateVisual;
        playback.Editor.FieldPreviewChanged += InvalidateVisual;
        playback.Editor.SelectionChanged += InvalidateVisual;
        playback.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(playback.Playing) ||
                e.PropertyName == nameof(playback.Position) && !playback.Playing)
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
        context.FillRectangle(Brushes.Transparent, new(Bounds.Size));
        if ((pending is null || drag is null ? Outline : drag with { Value = pending }) is not { } shape)
        {
            return;
        }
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
        (path ?? PathHandles.Resolve(shape))?.Draw(context);
        RigHandles.Resolve(shape, playback.Editor.Pipeline)?.Draw(context);
    }

    private PreviewOutline? Pick(Point point)
    {
        var editor = playback.Editor;
        foreach (var track in editor.Sequence.Tracks)
        {
            foreach (var clip in track.Clips)
            {
                if (!clip.HasPicture || editor.Now < clip.Start || editor.Now >= clip.End)
                {
                    continue;
                }
                var selection = new TimelineSelection(track.Id, clip.Id);
                var outline = PreviewOutline.Resolve(editor, Bounds.Size, view, selection);
                if (outline is not null && outline.Hit(point) >= 0)
                {
                    editor.Select(selection);
                    return outline;
                }
            }
        }
        return null;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (pointer is not null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || playback.Playing ||
            e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            return;
        }
        pressed = e.GetPosition(this);
        var outline = Outline;
        var controls = outline is null ? null : PathHandles.Resolve(outline);
        vertex = controls?.Hit(pressed) ?? -1;
        var joints = outline is null ? null : RigHandles.Resolve(outline, playback.Editor.Pipeline);
        if (vertex < 0 && outline is not null && joints?.Hit(pressed, playback.Editor.Selection.Property) is { } propertyKey)
        {
            Focus();
            var row = new TimelineRow(outline.Track, 0, 0, false, outline.Clip, Property: propertyKey);
            playback.Editor.RevealChannel(row);
            playback.Editor.Select(row.Selection);
            drag = outline;
            rig = joints;
            rigKey = propertyKey;
            pointer = e.Pointer;
            pointer.Capture(this);
            e.Handled = true;
            return;
        }
        if (vertex < 0 && (outline is null || outline.Hit(pressed) is -1 or 5))
        {
            outline = Pick(pressed) ?? outline;
        }
        if (outline is null)
        {
            return;
        }
        handle = outline.Hit(pressed);
        if (e.ClickCount > 1 && handle >= 0 && outline.Clip is { Text: not null } text)
        {
            EditText?.Invoke(text);
            e.Handled = true;
            return;
        }
        if (e.ClickCount == 1 && (handle >= 0 || vertex >= 0))
        {
            Focus();
            var editor = playback.Editor;
            if (vertex >= 0)
            {
                editor.Select(new(outline.Track.Id, outline.Clip?.Id));
            }
            else if (handle != 5)
            {
                var property = handle == 4 ? nameof(ClipTransform.Rotation) : nameof(ClipTransform.Scale);
                var row = new TimelineRow(outline.Track, 0, 0, false, outline.Clip, Property: property);
                editor.RevealChannel(row);
                editor.Select(row.Selection);
            }
            drag = outline;
            path = vertex >= 0 ? controls : null;
            pointer = e.Pointer;
            pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (pointer != e.Pointer)
        {
            return;
        }
        if (rig is not null && rigKey is not null)
        {
            rigValue = rig.Drag(rigKey, e.GetPosition(this));
        }
        else if (path is not null)
        {
            path = path.Drag(vertex, e.GetPosition(this));
        }
        else if (drag is not null)
        {
            pending = drag.Drag(handle, pressed, e.GetPosition(this), e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }
        else
        {
            return;
        }
        if (!previewQueued)
        {
            previewQueued = true;
            Dispatcher.UIThread.Post(() =>
            {
                previewQueued = false;
                ApplyDrag(previewOnly: true);
            }, DispatcherPriority.Render);
        }
        InvalidateVisual();
        e.Handled = true;
    }

    private void ApplyDrag(bool previewOnly)
    {
        if (drag is not { } source || source.Project != playback.Editor.Document)
        {
            return;
        }
        previewed |= previewOnly;
        if (rigValue is { } edited && rigKey is { } key && source.Clip is { } actor)
        {
            playback.Editor.ChangeRig(actor, key, edited, source.Time, previewOnly);
        }
        else if (path is not null && source.Clip is { } clip)
        {
            playback.Editor.ChangePoints(clip.Id, path.Mask, path.Points, previewOnly);
        }
        else if (pending is { } value && (previewOnly || source.Value != value))
        {
            playback.Editor.Transform(source.Track, source.Clip, source.Value, value, source.Time, previewOnly);
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (drag is null || pointer != e.Pointer)
        {
            return;
        }
        ApplyDrag(previewOnly: false);
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && pointer is not null)
        {
            Cancel();
            e.Handled = true;
        }
    }

    private void Cancel()
    {
        if (pointer?.Captured == this)
        {
            pointer.Capture(null);
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        pointer = null;
        if (rig is not null)
        {
            playback.Editor.ClearRigPreview();
        }
        if (previewed && drag?.Project == playback.Editor.Document)
        {
            playback.Editor.RestorePreview();
        }
        previewed = false;
        drag = null;
        pending = null;
        path = null;
        rig = null;
        rigKey = null;
        rigValue = null;
        vertex = -1;
        InvalidateVisual();
    }
}
