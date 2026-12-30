using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering;

/// <summary>Draws local geometry, path strokes and feathered masks.</summary>
public static class ShapePass
{
    private static SKPath Path(VectorKind kind, SKRect rect, BezierPoint[] points, bool closed, float radius)
    {
        var path = new SKPath();
        if (kind == VectorKind.Ellipse)
        {
            path.AddOval(rect);
        }
        else if (kind == VectorKind.Rectangle)
        {
            path.AddRoundRect(rect, radius, radius);
        }
        else if (points.Length > 0)
        {
            path.MoveTo((float)points[0].X, (float)points[0].Y);
            for (var i = 1; i < points.Length + (closed ? 1 : 0); i++)
            {
                var a = points[i - 1];
                var b = points[i % points.Length];
                path.CubicTo((float)(a.X + a.OutX), (float)(a.Y + a.OutY),
                    (float)(b.X + b.InX), (float)(b.Y + b.InY), (float)b.X, (float)b.Y);
            }
            if (closed)
            {
                path.Close();
            }
            path.Offset(rect.Left, rect.Top);
        }
        return path;
    }

    /// <summary>Draws fills and animated strokes inside local bounds.</summary>
    public static void Draw(SKCanvas canvas, SKRect box, ShapeLayer shape)
    {
        using var path = Path(shape.Kind, box, shape.Points, shape.Closed, (float)shape.Radius);
        using var paint = new SKPaint { IsAntialias = true, Color = new(shape.Fill), StrokeCap = SKStrokeCap.Round };
        using var gradient = Gradient(box, shape);
        using var blur = shape.Glow > 0 ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, (float)shape.Glow) : null;
        void DrawPath(SKPath target)
        {
            if (blur is not null)
            {
                paint.MaskFilter = blur;
                canvas.DrawPath(target, paint);
                paint.MaskFilter = null;
            }
            canvas.DrawPath(target, paint);
        }
        if (paint.Color.Alpha != 0 || gradient is not null)
        {
            if (gradient is not null)
            {
                paint.Color = SKColors.White;
            }
            paint.Shader = gradient;
            DrawPath(path);
            paint.Shader = null;
        }
        if (shape.StrokeWidth <= 0 || shape.StrokeEnd <= 0)
        {
            return;
        }
        paint.Style = SKPaintStyle.Stroke;
        paint.StrokeWidth = (float)shape.StrokeWidth;
        paint.Color = new(shape.Stroke);
        if (shape.StrokeEnd >= 1)
        {
            DrawPath(path);
            return;
        }
        using var measure = new SKPathMeasure(path);
        using var segment = new SKPath();
        if (measure.GetSegment(0, measure.Length * (float)shape.StrokeEnd, segment, true))
        {
            DrawPath(segment);
        }
    }

    private static SKShader? Gradient(SKRect box, ShapeLayer shape)
    {
        if (shape.GradientEnd is not { } end || box.IsEmpty)
        {
            return null;
        }
        SKColor[] colors = [new(shape.Fill), new(end)];
        if (!shape.Radial)
        {
            return SKShader.CreateLinearGradient(new(box.MidX, box.Top), new(box.MidX, box.Bottom),
                colors, null, SKShaderTileMode.Clamp);
        }
        var transform = SKMatrix.CreateScale(box.Width / 2, box.Height / 2)
            .PostConcat(SKMatrix.CreateTranslation(box.MidX, box.MidY));
        return SKShader.CreateRadialGradient(SKPoint.Empty, 1, colors, null, SKShaderTileMode.Clamp, transform);
    }

    /// <summary>Limits the mask's scope to an isolated transparent layer.</summary>
    public static void Mask(SKCanvas canvas, SKRect box, LayerMask mask, Action<SKCanvas> source)
    {
        if (mask.Disabled)
        {
            source(canvas);
            return;
        }
        var x = box.MidX + (float)(mask.Offset.X - mask.Width / 2);
        var y = box.MidY + (float)(mask.Offset.Y - mask.Height / 2);
        using var save = new SKAutoCanvasRestore(canvas);
        canvas.SaveLayer();
        source(canvas);
        using var blend = new SKPaint { BlendMode = mask.Inverted ? SKBlendMode.DstOut : SKBlendMode.DstIn };
        canvas.SaveLayer(blend);
        using var path = Path(mask.Kind, SKRect.Create(x, y, (float)mask.Width, (float)mask.Height), mask.Points, true, 0);
        using var feather = mask.Feather > 0 ? SKMaskFilter.CreateBlur(SKBlurStyle.Normal, (float)mask.Feather) : null;
        using var paint = new SKPaint { IsAntialias = true, MaskFilter = feather, Color = SKColors.White };
        canvas.DrawPath(path, paint);
        canvas.Restore();
        canvas.Restore();
    }
}
