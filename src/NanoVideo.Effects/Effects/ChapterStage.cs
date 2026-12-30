using SkiaSharp;
using static NanoVideo.Rendering.Effects.EffectInk;

namespace NanoVideo.Rendering.Effects;

internal static class ChapterStage
{
    internal static void Draw(SKCanvas canvas, EffectFrame data)
    {
        using var gradient = SKShader.CreateLinearGradient(new(0, 620), new(0, 1050),
            [new SKColor(5, 7, 17, 0), new SKColor(5, 7, 17, 194), new SKColor(5, 7, 17, 242)],
            [0, 0.46f, 1], SKShaderTileMode.Clamp);
        using var paint = new SKPaint { Shader = gradient, IsAntialias = true };
        canvas.DrawRect(0, 620, 1920, 460, paint);
        using var shade = SKShader.CreateRadialGradient(new(960, 530), 1160,
            [new SKColor(3, 7, 16, 6), new SKColor(3, 7, 16, 28), new SKColor(3, 7, 16, 93)],
            [0, .57f, 1], SKShaderTileMode.Clamp);
        paint.Shader = shade;
        canvas.DrawRect(0, 0, 1920, 1080, paint);
        if (string.IsNullOrWhiteSpace(data.Title))
        {
            return;
        }

        var local = (float)data.ChapterTime;
        var remaining = data.ChapterDuration > 0 ? (float)(data.ChapterDuration - local) : float.PositiveInfinity;
        var opacity = (data.Chapter <= 0 ? 1 : Ramp(0, .55f, local)) * Ramp(0, .55f, remaining);
        var accent = data.Color == 0 ? Gold : new SKColor(data.Color);
        var level = data.Spectrum.Length == 0 ? 0 : Math.Clamp(data.Spectrum.Max() * data.Gain, 0, 1);
        Title(canvas, Math.Max(0, data.Chapter), data.Title, opacity, accent, level, data.Style?.SplitTitlePrefix == true);
    }

    private static void Title(SKCanvas canvas, int index, string title, float opacity, SKColor accent, float level, bool splitPrefix)
    {
        var numeral = (index + 1L).ToString();
        var space = splitPrefix ? title.IndexOf(' ') : -1;
        if (space > 0 && space < title.Length - 1 && title[..space].All(c => char.IsAsciiDigit(c) || "IVXLCDM".Contains(c)))
        {
            numeral = title[..space];
            title = title[(space + 1)..];
        }
        using var text = Font(title, 53, true);
        using var number = Font(numeral, 27, true);
        using var paint = new SKPaint { Color = Opacity(accent, opacity), IsAntialias = true, StrokeWidth = 1.3f };
        var glyphs = title.EnumerateRunes().Select(r => r.ToString()).ToArray();
        var width = glyphs.Sum(s => text.MeasureText(s)) + 10 * (glyphs.Length - 1);
        var numeralWidth = number.MeasureText(numeral);
        var half = (width + numeralWidth + 50) * 0.5f;
        using var save = new SKAutoCanvasRestore(canvas);
        canvas.Translate(960, 994 + (1 - opacity) * 7);
        var scale = Math.Min(1, 930 / (half + 162));
        canvas.Scale(scale, scale);
        for (var sign = -1; sign <= 1; sign += 2)
        {
            var edge = sign * (half + 29);
            canvas.DrawLine(edge, 0, edge + sign * 118, 0, paint);
            canvas.DrawLine(edge + sign * 12, 4, edge + sign * 90, 4, paint);
            Star(canvas, edge, 0, 6, paint.Color);
            Star(canvas, edge + sign * 130, 0, 12.5f + 2 * level, paint.Color);
        }
        Label(canvas, numeral, -half, 0, number, paint, SKTextAlign.Left);
        var x = -half + numeralWidth + 50;
        Star(canvas, x - 25, 0, 5, paint.Color);
        foreach (var glyph in glyphs)
        {
            paint.Color = Opacity(SKColors.Black, opacity);
            Label(canvas, glyph, x, 2, text, paint, SKTextAlign.Left);
            paint.Color = Opacity(Ivory, opacity);
            Label(canvas, glyph, x, 0, text, paint, SKTextAlign.Left);
            x += text.MeasureText(glyph) + 10;
        }
    }
}
