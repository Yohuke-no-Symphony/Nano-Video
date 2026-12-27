using SkiaSharp;

namespace VisualMusic.Rendering.Effects;

internal static class EffectInk
{
    internal static SKColor Gold => new(255, 208, 133);
    internal static SKColor Ivory => new(255, 248, 225);

    internal static float Ramp(float a, float b, float x)
    {
        var n = Math.Clamp((x - a) / (b - a), 0, 1);
        return n * n * (3 - 2 * n);
    }

    internal static SKColor Opacity(SKColor color, float alpha) =>
        color.WithAlpha((byte)Math.Clamp((int)MathF.Round(alpha * color.Alpha), 0, 255));

    internal static SKColor Mix(SKColor a, SKColor b, float amount)
    {
        var t = Math.Clamp(amount, 0, 1);
        return new((byte)(a.Red + (b.Red - a.Red) * t), (byte)(a.Green + (b.Green - a.Green) * t),
            (byte)(a.Blue + (b.Blue - a.Blue) * t), (byte)(a.Alpha + (b.Alpha - a.Alpha) * t));
    }

    internal static void Glow(SKCanvas canvas, float x, float y, float width, float height, SKColor color)
    {
        if (color.Alpha == 0 || width <= 0 || height <= 0)
        {
            return;
        }
        using var save = new SKAutoCanvasRestore(canvas);
        canvas.Translate(x, y);
        canvas.Scale(width * 0.5f, height * 0.5f);
        using var shader = SKShader.CreateRadialGradient(new(0, 0), 1,
            [color, Opacity(color, 0.38f), color.WithAlpha(0)], [0, 0.44f, 1], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = shader, BlendMode = SKBlendMode.Plus };
        canvas.DrawRect(-1, -1, 2, 2, paint);
    }

    internal static void Star(SKCanvas canvas, float x, float y, float radius, SKColor color, float angle = 0)
    {
        using var path = new SKPath();
        for (var i = 0; i < 8; i++)
        {
            var length = i % 2 == 0 ? radius : radius * 0.18f;
            var a = angle + i * MathF.PI / 4;
            var point = new SKPoint(x + length * MathF.Cos(a), y + length * MathF.Sin(a));
            if (i == 0)
            {
                path.MoveTo(point);
            }
            else
            {
                path.LineTo(point);
            }
        }
        path.Close();
        using var paint = new SKPaint { Color = color, IsAntialias = true };
        canvas.DrawPath(path, paint);
    }

    internal static SKFont Font(string text, float size, bool serif = false)
    {
        var family = text.Any(char.IsLetter)
            ? (OperatingSystem.IsMacOS() ? serif ? "Songti SC" : "PingFang SC" : serif ? "SimSun" : "Microsoft YaHei")
            : OperatingSystem.IsMacOS() ? "DIN Alternate" : "Bahnschrift";
        using var face = SKTypeface.FromFamilyName(family, SKFontStyle.Bold);
        return new SKFont(face, size) { Edging = SKFontEdging.Antialias };
    }

    internal static void Label(SKCanvas canvas, string text, float x, float y, SKFont font, SKPaint paint,
        SKTextAlign alignment = SKTextAlign.Center)
    {
        font.MeasureText(text, out var bounds);
        canvas.DrawText(text, x, y - bounds.MidY, alignment, font, paint);
    }
}
