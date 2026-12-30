using System.Globalization;
using System.Text;
using NanoVideo.Core.Projects;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace NanoVideo.Rendering;

internal sealed class TextFont : IDisposable
{
    private readonly FontFace face;
    public SKFont Font { get; }
    public SKShaper Shaper => face.Shaper;

    public TextFont(TextStyle style, FontFace face)
    {
        this.face = face.Retain();
        Font = new(face.Typeface, (float)Math.Max(style.FontSize, 1))
        {
            Edging = SKFontEdging.Antialias,
            Hinting = SKFontHinting.None,
            Subpixel = true,
            Embolden = (style.Bold || style.Weight >= 700) && face.Typeface.FontWeight < 700,
            SkewX = style.Italic && face.Typeface.FontSlant == SKFontStyleSlant.Upright ? -.24f : 0
        };
    }

    public int? Missing(string text)
    {
        foreach (var rune in text.EnumerateRunes())
        {
            if (Rune.GetUnicodeCategory(rune) != UnicodeCategory.Format &&
                rune.Value is not (>= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF) &&
                !Font.ContainsGlyph(rune.Value))
            {
                return rune.Value;
            }
        }
        return null;
    }

    public void Dispose()
    {
        Font.Dispose();
        face.Dispose();
    }
}
