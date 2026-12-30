using SkiaSharp;

namespace NanoVideo.Rendering.Effects;

public static class EffectViewport
{
    /// <summary>Maps design coordinates to the canvas. Backgrounds fill the frame and foregrounds fit centrally by default. Stretch requires explicit selection.</summary>
    public static void Apply(SKCanvas canvas, SKSizeI size, IReadOnlyDictionary<string, string> settings, bool cover = false)
    {
        const float WIDTH = 1920;
        const float HEIGHT = 1080;
        var sx = size.Width / WIDTH;
        var sy = size.Height / HEIGHT;
        if (settings.GetValueOrDefault("Viewport") == "Stretch")
        {
            canvas.Scale(sx, sy);
            return;
        }

        var scale = cover ? Math.Max(sx, sy) : Math.Min(sx, sy);
        canvas.Translate((size.Width - WIDTH * scale) / 2, (size.Height - HEIGHT * scale) / 2);
        canvas.Scale(scale, scale);
    }
}
