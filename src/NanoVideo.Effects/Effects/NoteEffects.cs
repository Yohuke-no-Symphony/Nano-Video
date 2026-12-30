using SkiaSharp;
using static NanoVideo.Rendering.Effects.EffectInk;

namespace NanoVideo.Rendering.Effects;

public static class NoteEffects
{
    public static void DrawRing(SKCanvas canvas, EffectFrame data)
    {
        using var save = new SKAutoCanvasRestore(canvas);
        canvas.Translate(data.AnchorX * 1920, data.AnchorY * 1080);
        var accent = data.Color == 0 ? Gold : new SKColor(data.Color);
        var shade = new SKColor(22, 13, 39);
        using var disk = SKShader.CreateRadialGradient(new(0, 0), 141,
            [Opacity(shade, 0.76f), Opacity(shade, 0.58f), shade.WithAlpha(0)], [0, 0.45f, 1], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { IsAntialias = true, Shader = disk };
        canvas.DrawCircle(0, 0, 141, paint);
        paint.Shader = null;
        paint.Style = SKPaintStyle.Stroke;
        paint.Color = Opacity(accent, 0.09f + data.Pulse * 0.08f);
        paint.StrokeWidth = 7;
        canvas.DrawCircle(0, 0, 61, paint);
        paint.StrokeWidth = 1.65f;
        paint.Color = Opacity(accent, 0.94f);
        canvas.DrawCircle(0, 0, 59.5f, paint);
        paint.StrokeWidth = 0.85f;
        paint.Color = Opacity(accent, 0.6f);
        canvas.DrawCircle(0, 0, 55.75f, paint);
        paint.StrokeCap = SKStrokeCap.Round;
        using var spectrum = SKShader.CreateRadialGradient(new(0, 0), 106,
            [Mix(Ivory, accent, 0.38f), accent, new SKColor(255, 68, 46)], [0.6f, 0.78f, 1], SKShaderTileMode.Clamp);
        var bands = data.Style?.Bands ?? Math.Max(1, data.Spectrum.Length);
        for (var i = 0; i < bands; i++)
        {
            var energy = data.Band(i, bands);
            var end = 67 + energy * 39;
            var a = i * MathF.Tau / bands;
            var dx = MathF.Sin(a);
            var dy = -MathF.Cos(a);
            paint.Shader = spectrum;
            paint.Color = SKColors.White;
            paint.StrokeWidth = 2.55f;
            canvas.DrawLine(dx * 64, dy * 64, dx * end, dy * end, paint);
            paint.Shader = null;
            paint.Color = Opacity(Ivory, Ramp(0.02f, 0.49f, energy));
            paint.StrokeWidth = 1.1f;
            canvas.DrawLine(dx * (end + 1.75f) - dy, dy * (end + 1.75f) + dx,
                dx * (end + 1.75f) + dy, dy * (end + 1.75f) - dx, paint);
        }
        paint.Style = SKPaintStyle.Fill;
        var text = data.BarIndex < 0 ? "—" : (data.BarIndex + 1).ToString("D3");
        using var label = Label(data, text, 51);
        paint.Color = new SKColor(0, 0, 0, 158);
        label.Draw(canvas, 0.5f, 1.5f, paint, SKTextAlign.Center, true);
        paint.Color = Ivory;
        label.Draw(canvas, 0, 0, paint, SKTextAlign.Center, true);
        paint.Color = Opacity(accent, 0.78f);
        for (var sign = -1; sign <= 1; sign += 2)
        {
            canvas.DrawLine(-23, sign * 35.5f, 23, sign * 35.5f, paint);
            Star(canvas, 0, sign * 35.5f, 3, accent);
        }
    }

    public static void DrawBars(SKCanvas canvas, EffectFrame data)
    {
        using var local = data.Fonts is null ? new FontResolver() : null;
        if (local is not null)
        {
            data = data with { Fonts = local };
        }
        var speed = data.Speed > 0 ? data.Speed : 300;
        var accent = data.Color == 0 ? Gold : new SKColor(data.Color);
        using var save = new SKAutoCanvasRestore(canvas);
        canvas.Translate((data.AnchorX - 0.5f) * 1920, 888 + (data.AnchorY - 0.5f) * 1080);
        using var wash = SKShader.CreateLinearGradient(new(0, -56), new(0, 192),
            [new SKColor(20, 12, 34, 0), new SKColor(20, 12, 34, 215), new SKColor(8, 8, 22, 231)],
            [0, 0.18f, 1], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = wash, IsAntialias = true };
        canvas.DrawRect(0, -56, 1920, 248, paint);
        paint.Shader = null;
        var rows = new NoteRows(data);
        rows.DrawLabels(canvas);
        using var clip = new SKAutoCanvasRestore(canvas);
        canvas.ClipRect(new(109, -22, 1920, 184));
        canvas.SaveLayer();
        MeasureStrip(canvas, data, paint, accent, speed);
        foreach (var note in data.Notes)
        {
            rows.DrawNote(canvas, note, speed);
        }
        var top = rows.Lift;
        Glow(canvas, 960, 92, 55, 222 - 2 * top, Opacity(accent, 0.27f));
        using var line = SKShader.CreateLinearGradient(new(0, top), new(0, 184 - top),
            [Ivory.WithAlpha(0), Ivory, Ivory, Ivory.WithAlpha(0)], [0, .07f, .93f, 1], SKShaderTileMode.Clamp);
        paint.Shader = line;
        canvas.DrawRect(959.1f, top, 1.8f, 184 - 2 * top, paint);
        using var fade = SKShader.CreateLinearGradient(new(109, 0), new(1916, 0),
            [SKColors.Transparent, SKColors.White, SKColors.White, SKColors.Transparent],
            [0, 34f / 1807, 1755f / 1807, 1], SKShaderTileMode.Clamp);
        paint.Shader = fade;
        paint.BlendMode = SKBlendMode.DstIn;
        canvas.DrawPaint(paint);
        canvas.Restore();
    }

    private static void MeasureStrip(SKCanvas canvas, EffectFrame data, SKPaint paint, SKColor accent, float speed)
    {
        var now = data.Frame.TimeSeconds;
        var bars = data.Bars;
        var current = data.BarIndex;
        for (var i = 0; i < bars.Length; i++)
        {
            var x = 960 + (float)((bars[i] - now) * speed);
            var end = i + 1 == bars.Length ? 1920 : 960 + (float)((bars[i + 1] - now) * speed);
            if (end < 109 || x > 1920)
            {
                continue;
            }
            paint.Color = i == current ? Opacity(accent, 0.75f) : Opacity(Ivory, 0.24f);
            canvas.DrawRect(x, -1, end - x, 1, paint);
            paint.Color = i == current ? accent : new SKColor(222, 214, 219);
            canvas.DrawRect(x, -17, 2, 13, paint);
            using var label = Label(data, (i + 1).ToString("D3"), 18);
            label.Draw(canvas, x + 24, -10.5f, paint, SKTextAlign.Center, true);
        }
    }
}
