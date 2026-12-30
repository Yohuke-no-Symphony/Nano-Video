using Avalonia;
using Avalonia.Media;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Timeline;

internal sealed record PathHandles(bool Mask, Matrix Matrix, BezierPoint[] Points)
{
    public static PathHandles? Resolve(PreviewOutline outline)
    {
        if (outline.Clip is not { } source || !outline.Matrix.HasInverse)
        {
            return null;
        }
        var layer = LayerChannels.At(source, outline.Time);
        var origin = outline.Area.TopLeft;
        if (layer.Mask is { Disabled: false, Kind: VectorKind.Path } mask)
        {
            var center = outline.Area.Center;
            var offset = Matrix.CreateTranslation(center.X + mask.Offset.X - mask.Width / 2,
                center.Y + mask.Offset.Y - mask.Height / 2);
            return new(true, offset * outline.Matrix, mask.Points);
        }
        return layer.Shape is { Kind: VectorKind.Path } shape
            ? new(false, Matrix.CreateTranslation(origin.X, origin.Y) * outline.Matrix, shape.Points) : null;
    }

    private Point Handle(int id)
    {
        var p = Points[id / 3];
        var local = (id % 3) switch
        {
            1 => new Point(p.X + p.InX, p.Y + p.InY),
            2 => new Point(p.X + p.OutX, p.Y + p.OutY),
            _ => new Point(p.X, p.Y)
        };
        return Matrix.Transform(local);
    }

    public int Hit(Point pointer)
    {
        for (var i = 0; i < Points.Length * 3; i++)
        {
            if (((Vector)(Handle(i) - pointer)).Length <= 6)
            {
                return i;
            }
        }
        return -1;
    }

    public PathHandles Drag(int id, Point pointer)
    {
        var value = Matrix.Invert().Transform(pointer);
        var current = Points[id / 3];
        BezierPoint[] edited = [.. Points];
        edited[id / 3] = (id % 3) switch
        {
            1 => current with { InX = value.X - current.X, InY = value.Y - current.Y },
            2 => current with { OutX = value.X - current.X, OutY = value.Y - current.Y },
            _ => current with { X = value.X, Y = value.Y }
        };
        return this with { Points = edited };
    }

    public void Draw(DrawingContext context)
    {
        for (var i = 0; i < Points.Length; i++)
        {
            var center = Handle(i * 3);
            var a = Handle(i * 3 + 1);
            var b = Handle(i * 3 + 2);
            context.DrawLine(TimelinePaint.Active, center, a);
            context.DrawLine(TimelinePaint.Active, center, b);
            context.DrawEllipse(TimelinePaint.Text, TimelinePaint.Edge, a, 3, 3);
            context.DrawEllipse(TimelinePaint.Text, TimelinePaint.Edge, b, 3, 3);
            context.DrawEllipse(TimelinePaint.Accent, TimelinePaint.Edge, center, 5, 5);
        }
    }
}
