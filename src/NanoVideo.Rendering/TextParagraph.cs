using System.Globalization;
using HarfBuzzSharp;
using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering;

internal sealed class TextParagraph(Func<Guid, string?>? fontPath) : IDisposable
{
    private readonly List<(TextStyle Style, TextFont Font)> fonts = [];
    private readonly Dictionary<(TextFont Font, int Codepoint), TextFont> fallback = [];
    private readonly List<TextCluster> clusters = [];
    public IReadOnlyList<TextCluster> Clusters => clusters;

    public void Shape(TextLayer layer)
    {
        var elements = StringInfo.GetTextElementEnumerator(layer.Content);
        var run = new System.Text.StringBuilder();
        TextStyle? previous = null;
        TextFont? font = null;
        bool? direction = null;
        while (elements.MoveNext())
        {
            var offset = elements.ElementIndex;
            var value = elements.GetTextElement();
            var style = TextStyles.At(layer, offset);
            var next = Resolve(style, value);
            var newline = value is "\n" or "\r" or "\r\n" or "\u0085" or "\u2028" or "\u2029";
            var rtl = DirectionOf(value);
            if (newline || font != next || style != previous || direction.HasValue && rtl.HasValue && direction != rtl)
            {
                Flush();
            }
            if (newline)
            {
                clusters.Add(new("\n", style, next.Font, null, 0, clusters.Count, false));
                continue;
            }
            previous = style;
            font = next;
            direction ??= rtl;
            run.Append(value == "\t" ? "    " : value);
        }
        Flush();

        void Flush()
        {
            if (run.Length == 0)
            {
                return;
            }
            ShapeRun(run.ToString(), font!, previous!);
            run.Clear();
            direction = null;
        }
    }

    private static bool? DirectionOf(string value)
    {
        if (!char.IsLetterOrDigit(value, 0))
        {
            return null;
        }
        var point = char.ConvertToUtf32(value, 0);
        return point is >= 0x590 and <= 0x8FF or >= 0xFB1D and <= 0xFDFF or >= 0xFE70 and <= 0xFEFC;
    }

    private TextFont Resolve(TextStyle style, string value)
    {
        var normal = fonts.FirstOrDefault(item =>
            item.Style.FontAssetId == style.FontAssetId && item.Style.FaceIndex == style.FaceIndex &&
            item.Style.Family == style.Family && item.Style.Weight == style.Weight && item.Style.Width == style.Width &&
            item.Style.FontSize == style.FontSize && item.Style.Bold == style.Bold && item.Style.Italic == style.Italic).Font;
        if (normal is null)
        {
            normal = TextFont.Open(style, fontPath);
            fonts.Add((style, normal));
        }
        if (char.IsControl(value[0]) || normal.Missing(value) is not { } codepoint)
        {
            return normal;
        }
        if (!fallback.TryGetValue((normal, codepoint), out var result))
        {
            result = fallback.Where(pair => pair.Key.Font == normal)
                .Select(pair => pair.Value).Distinct().FirstOrDefault(font => font.Missing(value) is null);
            if (result is null && SKFontManager.Default.MatchCharacter(codepoint) is { } face)
            {
                result = new(style, face);
            }
            fallback.Add((normal, codepoint), result ?? normal);
        }
        return result ?? normal;
    }

    private void ShapeRun(string text, TextFont font, TextStyle style)
    {
        using var buffer = new HarfBuzzSharp.Buffer();
        buffer.AddUtf16(text);
        buffer.GuessSegmentProperties();
        var rtl = buffer.Direction == Direction.RightToLeft;
        var result = font.Shaper.Shape(buffer, font.Font);
        var positions = buffer.GlyphPositions;
        var total = positions.Sum(position => (double)position.XAdvance);
        var scale = total == 0 ? 0 : (float)(result.Width / total);
        var offsets = result.Clusters.Distinct().Order().Select(index => (int)index).ToArray();
        var start = clusters.Count;
        var x = 0f;
        for (var index = 0; index < result.Codepoints.Length;)
        {
            var cluster = result.Clusters[index];
            var end = index + 1;
            while (end < result.Codepoints.Length && result.Clusters[end] == cluster)
            {
                end++;
            }
            var logical = Array.BinarySearch(offsets, (int)cluster);
            var glyphs = new ushort[end - index];
            var points = new SKPoint[end - index];
            var width = 0f;
            for (var i = index; i < end; i++)
            {
                glyphs[i - index] = checked((ushort)result.Codepoints[i]);
                points[i - index] = new(result.Points[i].X - x, result.Points[i].Y);
                width += positions[i].XAdvance * scale;
            }
            using var builder = new SKTextBlobBuilder();
            builder.AddPositionedRun(glyphs, font.Font, points);
            var content = text[offsets[logical]..(logical + 1 == offsets.Length ? text.Length : offsets[logical + 1])];
            clusters.Add(new(content, style, font.Font, builder.Build(), width, start + logical, rtl));
            x += width;
            index = end;
        }
        if (rtl)
        {
            clusters.Reverse(start, clusters.Count - start);
        }
    }

    public void Dispose()
    {
        foreach (var cluster in clusters)
        {
            cluster.Blob?.Dispose();
        }
        foreach (var font in fonts.Select(item => item.Font).Concat(fallback.Values).Distinct())
        {
            font.Dispose();
        }
    }
}
