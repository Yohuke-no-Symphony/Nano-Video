using Avalonia;
using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed record PreviewOutline(ProjectDocument Project, Track Track, Clip? Clip, ClipTransform Value, Matrix Parent, double Time)
{
    public Rect Area { get; init; } = new(0, 0, Project.Width, Project.Height);
    private Point Anchor => new(Area.X + Area.Width * Value.AnchorX, Area.Y + Area.Height * Value.AnchorY);
    public Point Pivot => new(Anchor.X + Value.X, Anchor.Y + Value.Y);
    public Matrix Matrix => Local(Project, Value with
    {
        AnchorX = Anchor.X / Project.Width,
        AnchorY = Anchor.Y / Project.Height
    }) * Parent;

    public static PreviewOutline? Resolve(TimelineEditorViewModel editor, Size size, Matrix view, TimelineSelection? targetSelection = null)
    {
        var selection = targetSelection ?? editor.Selection;
        var document = editor.Document;
        var track = editor.Sequence.Tracks.FirstOrDefault(t => t.Id == selection.TrackId);
        if (track is null || size.Width <= 0 || size.Height <= 0 ||
            editor.Sequence.Hierarchy(track).Any(t => t.Locked || !t.Visible))
        {
            return null;
        }
        var clip = track.Clips.FirstOrDefault(c => c.Id == selection.ClipId);
        if (clip is null && track.Kind != TrackKind.Group || clip is not null && (!clip.HasPicture || editor.Now < clip.Start || editor.Now >= clip.End))
        {
            return null;
        }
        var fit = Math.Min(size.Width / document.Width, size.Height / document.Height);
        var parent = Matrix.Identity;
        foreach (var owner in editor.Sequence.Hierarchy(track).Skip(clip is null ? 1 : 0))
        {
            parent *= Local(document, TimelineEngine.TransformAt(owner.Transform, owner.Curves, editor.Now));
        }
        parent *= Matrix.CreateTranslation(-document.Width * .5, -document.Height * .5) * Matrix.CreateScale(fit, fit) *
            view * Matrix.CreateTranslation(size.Width * .5, size.Height * .5);
        var time = editor.Now - (clip?.Start ?? 0);
        var target = TimelineEngine.TransformAt(clip?.Transform ?? track.Transform, clip?.Curves ?? track.Curves, time);
        var area = new Rect(0, 0, document.Width, document.Height);
        if (clip is not null && editor.Pipeline?.ContentBounds(clip) is { } bounds)
        {
            area = new(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        }
        else if (clip?.Box is { } box)
        {
            area = new((document.Width - box.Width) / 2, (document.Height - box.Height) / 2, box.Width, box.Height);
        }
        return parent.HasInverse ? new(document, track, clip, target, parent, time) { Area = area } : null;
    }

    private static Matrix Local(ProjectDocument project, ClipTransform transform)
    {
        var x = project.Width * transform.AnchorX;
        var y = project.Height * transform.AnchorY;
        return Matrix.CreateTranslation(-x, -y) * Matrix.CreateScale(transform.ScaleX, transform.ScaleY) *
            Matrix.CreateRotation(transform.Rotation * Math.PI / 180) *
            Matrix.CreateTranslation(x + transform.X, y + transform.Y);
    }

    public Point[] Handles()
    {
        var matrix = Matrix;
        var a = matrix.Transform(Area.TopLeft);
        var b = matrix.Transform(Area.TopRight);
        var c = matrix.Transform(Area.BottomRight);
        var d = matrix.Transform(Area.BottomLeft);
        var middle = (a + b) * .5;
        var delta = (Vector)(c - b);
        var handle = middle + delta * (23 / Math.Max(1, delta.Length));
        return [a, b, c, d, handle];
    }

    public int Hit(Point point)
    {
        var handles = Handles();
        for (var i = handles.Length - 1; i >= 0; i--)
        {
            if (((Vector)(handles[i] - point)).Length <= 8)
            {
                return i;
            }
        }
        return Matrix.TryInvert(out var inverse) && Area.Contains(inverse.Transform(point))
            ? 5 : -1;
    }

    public ClipTransform Drag(int handle, Point pressed, Point current, bool free)
    {
        var parent = Parent.Invert();
        var from = parent.Transform(pressed);
        var to = parent.Transform(current);
        if (handle == 5)
        {
            return Value with { X = Value.X + to.X - from.X, Y = Value.Y + to.Y - from.Y };
        }
        var start = (Vector)(from - Pivot);
        var end = (Vector)(to - Pivot);
        if (handle == 4)
        {
            var delta = Math.Atan2(end.Y, end.X) - Math.Atan2(start.Y, start.X);
            return Value with { Rotation = Value.Rotation + Math.IEEERemainder(delta, 2 * Math.PI) * 180 / Math.PI };
        }
        if (start.Length < 1e-6)
        {
            return Value;
        }
        var x = end.Length / start.Length;
        var y = x;
        if (free)
        {
            var rotation = Matrix.CreateRotation(-Value.Rotation * Math.PI / 180);
            var first = rotation.Transform((Point)start);
            var last = rotation.Transform((Point)end);
            x = Math.Abs(first.X) > 1e-6 ? last.X / first.X : 1;
            y = Math.Abs(first.Y) > 1e-6 ? last.Y / first.Y : 1;
        }
        return Value with { ScaleX = Value.ScaleX * x, ScaleY = Value.ScaleY * y };
    }
}
