using SkiaSharp;

namespace NanoVideo.Rendering.Effects;

public static class EffectViewport
{
    /// <summary>把设计坐标映射到画布。背景默认铺满，前景默认完整居中。显式指定 Stretch 时才拉伸。</summary>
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
