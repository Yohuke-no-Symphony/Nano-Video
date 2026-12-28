using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering;

/// <summary>在指定框内排版并按字素簇显示文字。</summary>
public static class TextPass
{
    /// <summary>按 Unicode 文本元素切分，保留组合字符。</summary>
    public static string[] Elements(string value)
    {
        var elements = System.Globalization.StringInfo.GetTextElementEnumerator(value.ReplaceLineEndings("\n"));
        var result = new List<string>();
        while (elements.MoveNext())
        {
            result.Add(elements.GetTextElement());
        }
        return [.. result];
    }

    /// <summary>先排版整个段落，逐字改变可见度时保持其余文字的位置。</summary>
    public static void Draw(SKCanvas canvas, SKRect box, TextLayer text)
    {
        if (text.Reveal <= 0 || box.IsEmpty || text.Content.Length == 0)
        {
            return;
        }
        var letters = Elements(text.Content);
        using var face = SKTypeface.FromFamilyName(text.Family, text.Bold ? SKFontStyle.Bold : SKFontStyle.Normal);
        using var normal = new SKFont(face ?? SKTypeface.Default, (float)Math.Clamp(text.FontSize, 1, 8192))
        {
            Edging = SKFontEdging.Antialias
        };
        var fallback = new Dictionary<int, SKFont>();
        try
        {
            SKFont Resolve(string glyph)
            {
                var code = char.ConvertToUtf32(glyph, 0);
                if (normal.GetGlyph(code) != 0 || glyph == "\n")
                {
                    return normal;
                }
                if (!fallback.TryGetValue(code, out var font))
                {
                    using var matched = SKFontManager.Default.MatchCharacter(code);
                    font = new(matched ?? SKTypeface.Default, normal.Size) { Embolden = text.Bold };
                    fallback.Add(code, font);
                }
                return font;
            }
            var fonts = letters.Select(Resolve).ToArray();
            var widths = letters.Select((s, i) => fonts[i].MeasureText(s)).ToArray();
            var tracking = (float)text.Tracking;
            var advance = normal.Size * Math.Clamp((float)text.LineHeight, .5f, 5);
            var lines = new List<(int Start, int End, float Width)>();
            void Wrap(float limit)
            {
                lines.Clear();
                var start = 0;
                var width = 0f;
                for (var i = 0; i < letters.Length; i++)
                {
                    if (letters[i] == "\n")
                    {
                        lines.Add((start, i, width));
                        start = i + 1;
                        width = 0;
                        continue;
                    }
                    if (i > start && width + tracking + widths[i] > limit)
                    {
                        lines.Add((start, i, width));
                        start = i;
                        width = 0;
                    }
                    width += widths[i] + (i == start ? 0 : tracking);
                }
                lines.Add((start, letters.Length, width));
            }
            float Height() => (lines.Count - 1) * advance + normal.Size;
            var high = 1f;
            var low = 0f;
            Wrap(box.Width);
            if (Height() > box.Height || lines.Any(line => line.Width > box.Width))
            {
                for (var j = 0; j < 14; j++)
                {
                    var scale = (low + high) / 2;
                    Wrap(box.Width / scale);
                    if (Height() * scale <= box.Height && lines.All(line => line.Width * scale <= box.Width))
                    {
                        low = scale;
                    }
                    else
                    {
                        high = scale;
                    }
                }
                high = Math.Max(low, .0001f);
                Wrap(box.Width / high);
            }
            using var restore = new SKAutoCanvasRestore(canvas);
            canvas.Translate(box.MidX, box.MidY);
            canvas.Scale(high);
            using var paint = new SKPaint { IsAntialias = true };
            var baseline = -(lines.Count - 1) * advance / 2 + normal.Size * .36f;
            var color = new SKColor(text.Color);
            foreach (var line in lines)
            {
                var x = text.Alignment switch
                {
                    ParagraphAlign.Left => -box.Width / high / 2,
                    ParagraphAlign.Right => box.Width / high / 2 - line.Width,
                    _ => -line.Width / 2
                };
                for (var i = line.Start; i < line.End; i++)
                {
                    var fraction = Math.Clamp((text.Reveal * (letters.Length + 2) - i) / 3, 0, 1);
                    if (fraction > 0)
                    {
                        var opacity = (float)(fraction * fraction * (3 - 2 * fraction));
                        paint.Color = color.WithAlpha((byte)Math.Round(color.Alpha * opacity));
                        canvas.DrawText(letters[i], x, baseline + (float)text.Rise * (1 - opacity),
                            SKTextAlign.Left, fonts[i], paint);
                    }
                    x += widths[i] + tracking;
                }
                baseline += advance;
            }
        }
        finally
        {
            foreach (var font in fallback.Values)
            {
                font.Dispose();
            }
        }
    }
}
