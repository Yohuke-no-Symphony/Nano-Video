using System.Globalization;
using HarfBuzzSharp;
using NanoVideo.Core.Projects;
using SkiaSharp;

namespace NanoVideo.Rendering;

internal sealed class TextParagraph(FontResolver resolver, Guid? defaultFont = null) : IDisposable
{
    private readonly Dictionary<(Guid Id, int Index, double Size, int Weight, bool Bold, bool Italic, bool Packaged), TextFont?> fonts = [];
    private readonly HashSet<(Guid Id, int Index, int? Codepoint)> reported = [];
    private readonly List<TextCluster> clusters = [];
    public IReadOnlyList<TextCluster> Clusters => clusters;

    public void Shape(TextLayer layer, bool inspect = false)
    {
        var elements = StringInfo.GetTextElementEnumerator(layer.Content);
        var run = new System.Text.StringBuilder();
        TextStyle? previous = null;
        TextFont? font = null;
        bool? direction = null;
        var source = new List<int>();
        while (elements.MoveNext())
        {
            var offset = elements.ElementIndex;
            var value = elements.GetTextElement();
            var style = TextStyles.At(layer, offset);
            var next = Resolve(style, value, layer.Content, inspect);
            if (inspect)
            {
                continue;
            }
            var newline = value is "\n" or "\r" or "\r\n" or "\u0085" or "\u2028" or "\u2029";
            var rtl = DirectionOf(value);
            if (newline || font != next || style != previous || direction.HasValue && rtl.HasValue && direction != rtl)
            {
                Flush();
            }
            if (newline)
            {
                clusters.Add(new("\n", style, next.Font, null, 0, clusters.Count, false, offset));
                continue;
            }
            previous = style;
            font = next;
            direction ??= rtl;
            var expanded = value == "\t" ? "    " : value;
            run.Append(expanded);
            for (var i = 0; i < expanded.Length; i++)
            {
                source.Add(offset);
            }
        }
        Flush();

        void Flush()
        {
            if (run.Length == 0)
            {
                return;
            }
            ShapeRun(run.ToString(), font!, previous!, source);
            source.Clear();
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

    private TextFont Resolve(TextStyle style, string value, string text, bool inspect)
    {
        var id = style.FontAssetId ?? defaultFont ?? DefaultFonts.SansId;
        var primary = Open(id, style.FaceIndex, !style.FontAssetId.HasValue);
        if (primary is null)
        {
            Report(new(id, style.FaceIndex, null, text));
        }
        else if (Supports(primary))
        {
            return primary;
        }

        var preview = primary;
        foreach (var resource in DefaultFonts.Resources)
        {
            // Implicit fallbacks are distributed files, independent of project copies excluded from a frozen snapshot.
            var fallback = Open(resource.Id, 0, true);
            if (fallback is null)
            {
                Report(new(resource.Id, 0, null, text));
                continue;
            }
            preview ??= fallback;
            if (Supports(fallback))
            {
                return fallback;
            }
        }
        if (preview is null)
        {
            throw new InvalidDataException(new FontIssue(id, style.FaceIndex, null, text).Message);
        }
        Report(new(id, style.FaceIndex, preview.Missing(value), text));
        return preview;

        bool Supports(TextFont candidate) => char.IsControl(value[0]) || candidate.Missing(value) is null;

        TextFont? Open(Guid fontId, int index, bool packaged = false)
        {
            var key = (fontId, index, style.FontSize, style.Weight, style.Bold, style.Italic, packaged);
            if (!fonts.TryGetValue(key, out var font))
            {
                font = resolver.Open(style, fontId, index, inspect, packaged);
                fonts.Add(key, font);
            }
            return font;
        }

        void Report(FontIssue issue)
        {
            if (reported.Add((issue.AssetId, issue.FaceIndex, issue.Codepoint)))
            {
                resolver.Report(issue);
            }
        }
    }

    private void ShapeRun(string text, TextFont font, TextStyle style, List<int> source)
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
            clusters.Add(new(content, style, font.Font, builder.Build(), width, start + logical, rtl, source[(int)cluster]));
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
        foreach (var font in fonts.Values)
        {
            font?.Dispose();
        }
    }
}
