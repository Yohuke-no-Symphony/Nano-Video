using NanoVideo.Localization;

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
                throw new InvalidDataException(LanguageCatalog.Get("ExportChapterOrderInvalid"));
            }
            if (string.IsNullOrWhiteSpace(chapter.Title) || chapter.Title.Contains('\0'))
            {
                throw new InvalidDataException(LanguageCatalog.Format("ExportChapterTitleInvalid", i + 1));
            }
            result[i] = new(start, end, chapter.Title.ReplaceLineEndings("\n"));
        }
        return result;
    }

    private static long Milliseconds(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportChapterTimeInvalid"));
        }
        return checked((long)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero));
    }
}
