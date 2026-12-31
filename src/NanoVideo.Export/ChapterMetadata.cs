using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Export;

internal readonly record struct ChapterMetadata(long Start, long End, string Title)
{
    internal static VideoChapter[] ForRange(IEnumerable<TimelineMarker> markers, VideoTime start, VideoTime duration)
    {
        var final = Milliseconds(duration);
        var chapters = new List<VideoChapter>();
        TimelineMarker? preceding = null;
        var ordered = markers
            .Where(marker => marker.Kind == MarkerKind.Chapter && !string.IsNullOrWhiteSpace(marker.Name) &&
                marker.Start < start + duration)
            .OrderBy(marker => marker.Start);
        foreach (var marker in ordered)
        {
            if (marker.Start < start)
            {
                preceding = marker;
                continue;
            }
            var offset = marker.Start - start;
            if (Milliseconds(offset) >= final)
            {
                break;
            }
            chapters.Add(new(offset, marker.Name));
        }

        // Only carry a previous chapter over a representable gap. Keep authored collisions for Build to reject.
        if (preceding is not null && final > 0 && (chapters.Count == 0 || Milliseconds(chapters[0].StartSeconds) > 0))
        {
            chapters.Insert(0, new(0, preceding.Name));
        }
        return [.. chapters];
    }

    internal static ChapterMetadata[] Build(IReadOnlyList<VideoChapter>? chapters, VideoTime duration)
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

    private static long Milliseconds(VideoTime seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportChapterTimeInvalid"));
        }
        return checked((long)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero));
    }
}
