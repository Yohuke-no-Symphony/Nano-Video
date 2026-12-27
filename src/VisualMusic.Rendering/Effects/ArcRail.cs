using SkiaSharp;

namespace VisualMusic.Rendering.Effects;

internal readonly record struct ArcRail(float Height)
{
    internal const float WIDTH = 252;
    internal const float RADIUS = 3 * WIDTH;
    internal const float CENTER = 960;
    internal const float LINE = 871;
    internal const float HORIZON = 0.4f;

    internal float Y(float x)
    {
        var u = (x - CENTER) / RADIUS;
        return LINE - Height * u * u;
    }

    internal SKPoint Point(float offset, float scale, float dy = 0)
    {
        var x = CENTER + offset * scale;
        return new(x, Y(x) - (1 - scale) * 324 + dy);
    }

    internal static float Scale(double remaining, double lead) =>
        1 / (1 + 1.5f * (float)Math.Clamp(remaining / lead, 0, 1));

    internal void Across(SKCanvas canvas, float left, float right, float scale, float dy, SKPaint paint)
    {
        using var path = new SKPath();
        var a = Point(left, scale, dy);
        var b = Point(right, scale, dy);
        path.MoveTo(a);
        Bend(path, a, b);
        canvas.DrawPath(path, paint);
    }

    internal SKPath Strip(float x, float width, float far, float near)
    {
        var left = x - width * 0.5f;
        var right = x + width * 0.5f;
        var path = new SKPath();
        var a = Point(left, far);
        var b = Point(right, far);
        var c = Point(right, near);
        var d = Point(left, near);
        path.MoveTo(a);
        Bend(path, a, b);
        Bend(path, b, c);
        Bend(path, c, d);
        Bend(path, d, a);
        path.Close();
        return path;
    }

    // 透视平面上的直线经过相同的抛物线变换，保持长音、轨道和判定线重合。
    internal void Bend(SKPath path, SKPoint a, SKPoint b)
    {
        var dx = (b.X - a.X) / RADIUS;
        path.QuadTo((a.X + b.X) * 0.5f, (a.Y + b.Y) * 0.5f + Height * 0.5f * dx * dx, b.X, b.Y);
    }
}
