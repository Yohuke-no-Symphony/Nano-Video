using SkiaSharp;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Frames;

namespace NanoVideo.Rendering;

public static class LayerPass
{
    public static SKRect Cover(SKSizeI image, SKSizeI size)
    {
        var scale = Math.Max((float)size.Width / image.Width, (float)size.Height / image.Height);
        var w = image.Width * scale;
        var h = image.Height * scale;
        return SKRect.Create((size.Width - w) / 2, (size.Height - h) / 2, w, h);
    }

    public static SKMatrix Matrix(ClipTransform transform, SKSizeI size)
    {
        var x = (float)(size.Width * transform.Anchor.X);
        var y = (float)(size.Height * transform.Anchor.Y);
        return SKMatrix.CreateTranslation((float)transform.Position.X + x, (float)transform.Position.Y + y)
            .PreConcat(SKMatrix.CreateRotationDegrees((float)transform.Rotation))
            .PreConcat(SKMatrix.CreateScale((float)transform.Scale.X, (float)transform.Scale.Y))
            .PreConcat(SKMatrix.CreateTranslation(-x, -y));
    }

    public static void Apply(SKCanvas canvas, SKSizeI size, ClipTransform transform, Action<SKCanvas> layer)
    {
        if (transform.Opacity <= 0)
        {
            return;
        }
        using var restore = new SKAutoCanvasRestore(canvas);
        if (transform.Opacity < 1 || transform.BlendMode != BlendMode.Normal)
        {
            using var paint = new SKPaint
            {
                Color = SKColors.White.WithAlpha((byte)Math.Round(Math.Clamp(transform.Opacity, 0, 1) * 255)),
                BlendMode = transform.BlendMode switch
                {
                    BlendMode.Add => SKBlendMode.Plus,
                    BlendMode.Multiply => SKBlendMode.Multiply,
                    BlendMode.Screen => SKBlendMode.Screen,
                    BlendMode.Overlay => SKBlendMode.Overlay,
                    BlendMode.Darken => SKBlendMode.Darken,
                    BlendMode.Lighten => SKBlendMode.Lighten,
                    _ => SKBlendMode.SrcOver
                }
            };
            canvas.SaveLayer(paint);
        }
        canvas.Concat(Matrix(transform, size));
        layer(canvas);
    }

    public static void Mask(SKCanvas canvas, Action<SKCanvas> draw, Action<SKCanvas> mask)
    {
        using var save = new SKAutoCanvasRestore(canvas);
        canvas.SaveLayer();
        draw(canvas);
        using var paint = new SKPaint { BlendMode = SKBlendMode.DstIn };
        canvas.SaveLayer(paint);
        mask(canvas);
        canvas.Restore();
        canvas.Restore();
    }

    public static void Particles(SKCanvas canvas, FrameContext frame, SKSizeI size, uint color, float energy, int seed)
    {
        var random = new Random(seed);
        var t = frame.TimeSeconds;
        using var paint = new SKPaint { IsAntialias = true, Color = new(color) };
        for (var i = 0; i < 160; i++)
        {
            var origin = random.NextDouble();
            var phase = random.NextDouble();
            var age = (t * (.035 + .09 * random.NextDouble()) + phase) % 1;
            var x = (origin + .017 * Math.Sin(4 * age + phase * Math.Tau)) * size.Width;
            var y = (1 - age) * size.Height;
            var radius = Math.Clamp(energy, 0, 2) * (1 + random.NextDouble() * 5) * Math.Sin(age * Math.PI);
            canvas.DrawCircle((float)x, (float)y, (float)radius, paint);
        }
    }
}
