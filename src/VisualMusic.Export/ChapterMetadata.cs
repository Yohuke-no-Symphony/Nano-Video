using System.Text;

namespace VisualMusic.Export;

internal static class ChapterMetadata
{
    internal static string? Build(IReadOnlyList<VideoChapter>? chapters, double duration)
    {
        if (chapters == null || chapters.Count == 0)
        {
            return null;
        }
        var result = new StringBuilder(";FFMETADATA1\n");
        var final = Milliseconds(duration);
        for (var i = 0; i < chapters.Count; i++)
        {
            var chapter = chapters[i];
            var start = Milliseconds(chapter.StartSeconds);
            var end = i + 1 < chapters.Count ? Milliseconds(chapters[i + 1].StartSeconds) : final;
            if (start < 0 || end <= start || end > final)
            {
                throw new InvalidDataException("章节必须按时间递增，在音频范围内，且不能落在同一毫秒。");
            }
            if (string.IsNullOrWhiteSpace(chapter.Title) || chapter.Title.Contains('\0'))
            {
                throw new InvalidDataException($"第 {i + 1} 章的标题无效。");
            }
            result.Append("[CHAPTER]\nTIMEBASE=1/1000\nSTART=").Append(start)
                .Append("\nEND=").Append(end).Append("\ntitle=");
            foreach (var c in chapter.Title.ReplaceLineEndings("\n"))
            {
                if (c is '\\' or ';' or '#' or '=' or '\n')
                {
                    result.Append('\\');
                }
                result.Append(c);
            }
            result.Append('\n');
        }
        return result.ToString();
    }

    private static long Milliseconds(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
        {
            throw new InvalidDataException("章节时间无效。");
        }
        return checked((long)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero));
    }
}
