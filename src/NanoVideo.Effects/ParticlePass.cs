using SkiaSharp;
using NanoVideo.Core.Frames;

namespace NanoVideo.Rendering;

public static class ParticlePass
{
    public static void Draw(SKCanvas canvas, FrameContext frame, SKSizeI size, uint color, float energy, int seed)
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
