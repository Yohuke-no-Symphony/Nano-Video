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
        Title(canvas, data, data.Title, opacity, accent, level, data.Style?.SplitTitlePrefix == true);
    }

    private static void Title(SKCanvas canvas, EffectFrame data, string title, float opacity, SKColor accent, float level, bool splitPrefix)
    {
        var numeral = (Math.Max(0, data.Chapter) + 1L).ToString();
        var space = splitPrefix ? title.IndexOf(' ') : -1;
        if (space > 0 && space < title.Length - 1 && title[..space].All(c => char.IsAsciiDigit(c) || "IVXLCDM".Contains(c)))
        {
            numeral = title[..space];
            title = title[(space + 1)..];
        }
        using var text = Label(data, title, 53, true, 10);
        using var number = Label(data, numeral, 27, true);
        using var paint = new SKPaint { Color = Opacity(accent, opacity), IsAntialias = true, StrokeWidth = 1.3f };
        var half = (text.Width + number.Width + 50) * 0.5f;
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
        number.Draw(canvas, -half, 0, paint, centerVertically: true);
        var x = -half + number.Width + 50;
        Star(canvas, x - 25, 0, 5, paint.Color);
        paint.Color = Opacity(SKColors.Black, opacity);
        text.Draw(canvas, x, 2, paint, centerVertically: true);
        paint.Color = Opacity(Ivory, opacity);
        text.Draw(canvas, x, 0, paint, centerVertically: true);
    }
}
