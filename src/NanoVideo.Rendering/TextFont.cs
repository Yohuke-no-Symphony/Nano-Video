using System.Globalization;
using System.Text;
using NanoVideo.Core.Projects;
using SkiaSharp;
using SkiaSharp.HarfBuzz;

namespace NanoVideo.Rendering;

internal sealed class TextFont : IDisposable
{
    private readonly SKTypeface face;
    public SKFont Font { get; }
    public SKShaper Shaper { get; }

    public TextFont(TextStyle style, SKTypeface face)
    {
        this.face = face;
        Font = new(face, (float)Math.Max(style.FontSize, 1))
        {
            Edging = SKFontEdging.Antialias,
            Hinting = SKFontHinting.None,
            Subpixel = true,
            Embolden = (style.Bold || style.Weight >= 700) && face.FontWeight < 700,
            SkewX = style.Italic && face.FontSlant == SKFontStyleSlant.Upright ? -.24f : 0
        };
        Shaper = new(face);
    }

    public static TextFont Open(TextStyle style, Func<Guid, string?>? fontPath)
    {
        SKTypeface? face = null;
        if (style.FontAssetId is { } id && fontPath?.Invoke(id) is { } path && File.Exists(path))
        {
            face = SKTypeface.FromFile(path, Math.Max(style.FaceIndex, 0));
        }
        using var variant = new SKFontStyle(Math.Clamp(style.Bold ? Math.Max(style.Weight, 700) : style.Weight, 1, 1000),
            Math.Clamp(style.Width, 1, 9), style.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
        face ??= SKTypeface.FromFamilyName(string.IsNullOrWhiteSpace(style.Family) ? null : style.Family, variant);
        return new(style, face ?? SKTypeface.Default);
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
        Shaper.Dispose();
        Font.Dispose();
        if (!ReferenceEquals(face, SKTypeface.Default))
        {
            face.Dispose();
        }
    }
}
