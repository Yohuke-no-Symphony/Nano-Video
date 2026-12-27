using SkiaSharp;
using VisualMusic.Core.Frames;

namespace VisualMusic.Rendering;

public static class LayerPass
{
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
