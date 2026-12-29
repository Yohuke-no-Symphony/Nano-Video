namespace NanoVideo.Rendering;

internal sealed record TextLine(TextCluster[] Glyphs, float Width, float Ascent, float Descent, float Advance)
{
    public static List<TextLine> Wrap(IReadOnlyList<TextCluster> clusters, float width, int mode, float lineHeight)
    {
        var lines = new List<TextLine>();
        var start = 0;
        while (start < clusters.Count)
        {
            var length = 0f;
            var breakAt = -1;
            var end = start;
            while (end < clusters.Count && !clusters[end].IsNewline)
            {
                var glyph = clusters[end];
                var next = length + glyph.Width + (end > start ? clusters[end - 1].Tracking : 0);
                if (end > start && mode != 0)
                {
                    if (clusters[end - 1].CanBreakBefore(glyph))
                    {
                        breakAt = end;
                    }
                    if (next > width && (mode != 1 || !glyph.IsSpace))
                    {
                        if (mode == 1 && breakAt > start)
                        {
                            end = breakAt;
                        }
                        break;
                    }
                }
                length = next;
                end++;
            }
            var stop = end;
            if (mode == 1 && end != clusters.Count && !clusters[end].IsNewline)
            {
                while (stop > start && clusters[stop - 1].IsSpace)
                {
                    stop--;
                }
            }
            Append(start, stop);
            if (end < clusters.Count && clusters[end].IsNewline)
            {
                end++;
                if (end == clusters.Count)
                {
                    Append(end - 1, end - 1);
                }
            }
            start = end;
        }
        return lines;

        void Append(int first, int stop)
        {
            var glyphs = new TextCluster[stop - first];
            var ascent = clusters[first].Ascent;
            var descent = clusters[first].Descent;
            var size = clusters[first].Font.Size;
            for (var index = first; index < stop; index++)
            {
                var cluster = clusters[index];
                glyphs[index - first] = cluster;
                ascent = Math.Max(ascent, cluster.Ascent);
                descent = Math.Max(descent, cluster.Descent);
                size = Math.Max(size, cluster.Font.Size);
            }
            for (var index = 0; index < glyphs.Length;)
            {
                var end = index + 1;
                if (glyphs[index].RightToLeft)
                {
                    while (end < glyphs.Length && glyphs[end].RightToLeft)
                    {
                        end++;
                    }
                    Array.Reverse(glyphs, index, end - index);
                }
                index = end;
            }
            var measured = glyphs.Sum(glyph => glyph.Width + glyph.Tracking) - (glyphs.LastOrDefault()?.Tracking ?? 0);
            lines.Add(new(glyphs, measured, ascent, descent, size * lineHeight));
        }
    }

    public static float Height(List<TextLine> lines)
    {
        var result = lines[0].Ascent + lines[0].Descent;
        for (var i = 1; i < lines.Count; i++)
        {
            result += (lines[i - 1].Advance + lines[i].Advance) / 2;
        }
        return result + (lines[^1].Ascent + lines[^1].Descent - lines[0].Ascent - lines[0].Descent) / 2;
    }
}
