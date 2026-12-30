using NanoVideo.Core.Vfx;
using SkiaSharp;

namespace NanoVideo.Rendering;

public static class VfxRenderer
{
    public static VfxMask ReadMask(SKImage image)
    {
        using var coverage = new SKBitmap(image.Width, image.Height, SKColorType.Alpha8, SKAlphaType.Premul);
        if (!image.ReadPixels(coverage.Info, coverage.GetPixels(), coverage.RowBytes, 0, 0))
        {
            throw new InvalidDataException(nameof(image));
        }
        if (coverage.RowBytes == image.Width)
        {
            return new(image.Width, image.Height, coverage.GetPixelSpan());
        }
        var rows = coverage.GetPixelSpan();
        var pixels = new byte[checked(image.Width * image.Height)];
        for (var y = 0; y < image.Height; y++)
        {
            rows.Slice(y * coverage.RowBytes, image.Width).CopyTo(pixels.AsSpan(y * image.Width));
        }
        return new(image.Width, image.Height, pixels);
    }

    public static void Draw(SKCanvas canvas, SKSizeI size, VfxFrame frame, SKImage? texture = null, bool simplified = false)
    {
        if (!simplified)
        {
            DrawTrails(canvas, size, frame);
        }
        using var paint = new SKPaint { IsAntialias = !simplified };
        using var halo = new SKPaint { IsAntialias = true };
        var glow = simplified ? 0f : (float)frame.Settings.Glow;
        foreach (var particle in frame.Particles)
        {
            var (center, radius, color) = Sprite(size, frame, particle);
            if (radius <= 0 || color.Alpha == 0)
            {
                continue;
            }
            if (glow > 0)
            {
                var reach = radius * (1 + 3 * glow);
                var bright = color.WithAlpha((byte)Math.Round(color.Alpha * Math.Min(1, glow * .55f)));
                using var shader = SKShader.CreateRadialGradient(center, reach,
                    [bright, color.WithAlpha(0)], [0, 1], SKShaderTileMode.Clamp);
                halo.Shader = shader;
                canvas.DrawCircle(center, reach, halo);
            }
            if (texture is null)
            {
                paint.Color = color;
                canvas.DrawCircle(center, radius, paint);
            }
            else
            {
                using var tint = SKColorFilter.CreateBlendMode(color, SKBlendMode.Modulate);
                paint.ColorFilter = tint;
                canvas.DrawImage(texture, SKRect.Create(center.X - radius, center.Y - radius, radius * 2, radius * 2),
                    new SKSamplingOptions(SKFilterMode.Linear), paint);
            }
        }
    }

    internal static (SKPoint Center, float Radius, SKColor Color) Sprite(SKSizeI size, VfxFrame frame, VfxParticle particle)
    {
        var settings = frame.Settings;
        var t = Math.Clamp((frame.Seconds - particle.Born) / particle.Lifetime, 0, 1);
        var radius = particle.Radius * Math.Min(size.Width, size.Height) * (1 + t * (settings.EndScale - 1));
        var start = new SKColor(settings.Color);
        var end = new SKColor(settings.EndColor);
        byte Mix(byte a, byte b) => (byte)Math.Round(a + (b - a) * t);
        var alpha = Mix(start.Alpha, end.Alpha);
        if (settings.Twinkle != 0)
        {
            var phase = frame.Seconds * settings.Twinkle * Math.Tau + particle.Phase;
            alpha = (byte)Math.Round(alpha * (.64 + .36 * Math.Sin(phase)));
        }
        return (new((float)(particle.Position.X * size.Width), (float)(particle.Position.Y * size.Height)),
            (float)radius, new(Mix(start.Red, end.Red), Mix(start.Green, end.Green), Mix(start.Blue, end.Blue), alpha));
    }

    internal static void DrawTrails(SKCanvas canvas, SKSizeI size, VfxFrame frame)
    {
        if (frame.Trails.Length == 0 || frame.Settings.TrailSeconds <= 0)
        {
            return;
        }
        var alive = frame.Particles.ToDictionary(p => p.Id, p => Sprite(size, frame, p));
        using var paint = new SKPaint { IsAntialias = true, StrokeCap = SKStrokeCap.Round, Style = SKPaintStyle.Stroke };
        foreach (var trail in frame.Trails)
        {
            if (!alive.TryGetValue(trail.Id, out var sprite))
            {
                continue;
            }
            var fade = Math.Clamp(1 - (frame.Seconds - trail.EndTime) / frame.Settings.TrailSeconds, 0, 1);
            paint.StrokeWidth = sprite.Radius * (float)(1.6 * fade);
            paint.Color = sprite.Color.WithAlpha((byte)Math.Round(sprite.Color.Alpha * fade * .75));
            canvas.DrawLine((float)(trail.From.X * size.Width), (float)(trail.From.Y * size.Height),
                (float)(trail.To.X * size.Width), (float)(trail.To.Y * size.Height), paint);
        }
    }
}
