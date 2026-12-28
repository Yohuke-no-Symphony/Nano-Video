namespace NanoVideo.Export;

internal readonly record struct ChapterMetadata(long Start, long End, string Title)
{
    internal static ChapterMetadata[] Build(IReadOnlyList<VideoChapter>? chapters, double duration)
    {
        if (chapters == null || chapters.Count == 0)
        {
            return [];
        }
        var result = new ChapterMetadata[chapters.Count];
        var final = Milliseconds(duration);
        for (var i = 0; i < chapters.Count; i++)
        {
            var chapter = chapters[i];
            var start = Milliseconds(chapter.StartSeconds);
            var end = i + 1 < chapters.Count ? Milliseconds(chapters[i + 1].StartSeconds) : final;
            if (start < 0 || end <= start || end > final)
            {
                throw new InvalidDataException("章节必须按时间递增，在导出范围内，且不能落在同一毫秒。");
            }
            if (string.IsNullOrWhiteSpace(chapter.Title) || chapter.Title.Contains('\0'))
            {
                throw new InvalidDataException($"第 {i + 1} 章的标题无效。");
            }
            result[i] = new(start, end, chapter.Title.ReplaceLineEndings("\n"));
        }
        return result;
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
