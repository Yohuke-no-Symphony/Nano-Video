using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering;

/// <summary>Single-line text for command and effect labels, shaped and measured with the project font chain.</summary>
public sealed class TextLabel : IDisposable
{
    private readonly TextParagraph paragraph;
    private readonly TextLine? line;
    private readonly float center;
    public float Width => line?.Width ?? 0;
    public float Ascent => line?.Ascent ?? 0;

    public TextLabel(TextLayer text, FontResolver? fonts = null, Guid? defaultFont = null)
    {
        using var local = fonts is null ? new FontResolver() : null;
        paragraph = new(fonts ?? local!, defaultFont);
        try
        {
            paragraph.Shape(text with { Content = text.Content.ReplaceLineEndings(" ") });
            line = TextLine.Wrap(paragraph.Clusters, float.PositiveInfinity, 0, 1).FirstOrDefault();
            if (line is null)
            {
                return;
            }
            var top = 0f;
            var bottom = 0f;
            foreach (var glyph in line.Glyphs)
            {
                glyph.Font.MeasureText(glyph.Content, out var bounds);
                top = Math.Min(top, bounds.Top);
                bottom = Math.Max(bottom, bounds.Bottom);
            }
            center = (top + bottom) / 2;
        }
        catch
        {
            paragraph.Dispose();
            throw;
        }
    }

    public void Draw(SKCanvas canvas, float x, float y, SKPaint paint, SKTextAlign alignment = SKTextAlign.Left,
        bool centerVertically = false)
    {
        if (line is null)
        {
            return;
        }
        x -= alignment switch { SKTextAlign.Center => line.Width / 2, SKTextAlign.Right => line.Width, _ => 0 };
        y -= centerVertically ? center : 0;
        foreach (var glyph in line.Glyphs)
        {
            if (glyph.Blob is { } blob)
            {
                canvas.DrawText(blob, x, y, paint);
            }
            x += glyph.Width + glyph.Tracking;
        }
    }

    public void Dispose() => paragraph.Dispose();
}
