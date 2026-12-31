using Avalonia;
using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed record PreviewOutline(ProjectDocument Project, Track Track, Clip? Clip, ClipTransform Value, Matrix Parent, VideoTime Time)
{
    public Rect Area { get; init; } = new(0, 0, Project.Width, Project.Height);
    private Point Anchor => new(Area.X + Area.Width * Value.Anchor.X, Area.Y + Area.Height * Value.Anchor.Y);
    public Point Pivot => new(Anchor.X + Value.Position.X, Anchor.Y + Value.Position.Y);
    public Matrix Matrix => Local(Project, Value with
    {
        Anchor = new(Anchor.X / Project.Width, Anchor.Y / Project.Height)
    }) * Parent;

    public static PreviewOutline? Resolve(TimelineEditorViewModel editor, Size size, Matrix view, TimelineSelection? targetSelection = null)
    {
        var selection = targetSelection ?? editor.Selection;
        var document = editor.Document;
        var sequence = editor.FieldPreview ?? editor.Sequence;
        var track = sequence.Tracks.FirstOrDefault(t => t.Id == selection.TrackId);
        if (track is null || size.Width <= 0 || size.Height <= 0 ||
            sequence.Hierarchy(track).Any(t => t.Locked || !t.Visible))
        {
            return null;
        }
        var clip = track.Clips.FirstOrDefault(c => c.Id == selection.ClipId);
        if (clip is null && track.Kind != TrackKind.Group || clip is not null && (!clip.HasPicture || editor.Now < clip.Start || editor.Now >= clip.End))
        {
            return null;
        }
        var fit = Math.Min(size.Width / document.Width, size.Height / document.Height);
        var properties = editor.Properties();
        ClipTransform Transform(Guid id, ClipTransform manual, AnimationCurve[] curves, double local)
        {
            if (properties is not null)
            {
                properties.TryTransform(id, out var result, out _);
                return result;
            }
            return TimelineEngine.TransformAt(manual, curves, local);
        }
        var parent = Matrix.Identity;
        foreach (var owner in sequence.Hierarchy(track).Skip(clip is null ? 1 : 0))
        {
            parent *= Local(document, Transform(owner.Id, owner.Transform, owner.Curves, editor.Now));
        }
        parent *= Matrix.CreateTranslation(-document.Width * .5, -document.Height * .5) * Matrix.CreateScale(fit, fit) *
            view * Matrix.CreateTranslation(size.Width * .5, size.Height * .5);
        var time = editor.Now - (clip?.Start ?? 0);
        var target = Transform(clip?.Id ?? track.Id, clip?.Transform ?? track.Transform, clip?.Curves ?? track.Curves, time);
        var area = new Rect(0, 0, document.Width, document.Height);
        var layer = clip;
        if (clip is not null && LayerChannels.HasLayout(clip))
        {
            const string key = LayerChannels.LAYOUT_SIZE;
            var sizeAtTime = AnimationCurve.SampleVector(clip.Curves, key, time, LayerChannels.VectorValue(clip, key, document));
            if (properties is not null && (clip.Drivers.ContainsKey(key) || clip.Bakes.ContainsKey(key)) &&
                properties.TryRead(clip.Id, key, out var driven, out _, sizeAtTime))
            {
                sizeAtTime = driven.Vector;
            }
            layer = LayerChannels.With(clip, key, sizeAtTime);
        }
        if (layer is not null && editor.Pipeline?.ContentBounds(layer) is { } bounds)
        {
            area = new(bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        }
        else if (layer?.Box is { } box)
        {
            area = new((document.Width - box.Width) / 2, (document.Height - box.Height) / 2, box.Width, box.Height);
        }
        return parent.HasInverse ? new(document, track, clip, target, parent, time) { Area = area } : null;
    }

    private static Matrix Local(ProjectDocument project, ClipTransform transform)
    {
        var x = project.Width * transform.Anchor.X;
        var y = project.Height * transform.Anchor.Y;
        return Matrix.CreateTranslation(-x, -y) * Matrix.CreateScale(transform.Scale.X, transform.Scale.Y) *
            Matrix.CreateRotation(transform.Rotation * Math.PI / 180) *
            Matrix.CreateTranslation(x + transform.Position.X, y + transform.Position.Y);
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
            return Value with { Position = Value.Position + new Vector2(to.X - from.X, to.Y - from.Y) };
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
        return Value with { Scale = Value.Scale * new Vector2(x, y) };
    }
}
