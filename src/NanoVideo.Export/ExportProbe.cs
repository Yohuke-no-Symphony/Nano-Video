using System.Globalization;
using System.Text.Json;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Export;

internal static class ExportProbe
{
    internal static async Task<double?> CopyDurationAsync(string ffprobe, string audio, double duration,
        CancellationToken token)
    {
        var output = await ExportTool.RunAsync(ffprobe, [
            "-v", "error", "-select_streams", "a:0", "-show_entries",
            "stream=codec_name,codec_tag_string,sample_rate,duration,start_time:format=format_name",
            "-of", "json", audio
        ], token).ConfigureAwait(false);
        using var document = JsonDocument.Parse(output!);
        var root = document.RootElement;
        if (!root.TryGetProperty("streams", out var streams) || streams.GetArrayLength() == 0)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportNoAudioStream"));
        }
        var stream = streams[0];
        if (!root.TryGetProperty("format", out var format) ||
            Text(format, "format_name")?.Split(',').Contains("mp4") != true ||
            Text(stream, "codec_name") != "aac" || Text(stream, "codec_tag_string") != "mp4a" ||
            !int.TryParse(Text(stream, "sample_rate"), out var rate) || rate <= 0 ||
            !double.TryParse(Text(stream, "start_time"), CultureInfo.InvariantCulture, out var startTime) ||
            !double.TryParse(Text(stream, "duration"), CultureInfo.InvariantCulture, out var length))
        {
            return null;
        }
        // 解码缓存可能包含最后一包的编码填充。按容器里的有效播放区间封装，保留开头的预滚。
        var padding = (duration - length) * rate;
        return length > 0 && Math.Abs(startTime) < 1d / rate && padding is >= -1 and <= 1024
            ? length : null;
    }

    internal static async Task VerifyAsync(string probe, string path, ProjectDocument document, VideoCodec codec,
        long count, PreparedAudio audio, ChapterMetadata[] chapters, CancellationToken token)
    {
        var json = await ExportTool.RunAsync(probe,
            ["-v", "error", "-show_streams", "-show_chapters", "-show_entries", "frame=media_type,best_effort_timestamp",
                "-read_intervals", "%+#12", "-of", "json", path], token).ConfigureAwait(false);
        using var result = JsonDocument.Parse(json!);
        var streams = result.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var video = streams.Where(s => Text(s, "codec_type") == "video").ToArray();
        var sound = streams.Where(s => Text(s, "codec_type") == "audio").ToArray();
        if (video.Length != 1 || sound.Length != (audio.FilePath == null ? 0 : 1))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportStreamCountMismatch"));
        }
        if (!result.RootElement.TryGetProperty("frames", out var decoded) ||
            !decoded.EnumerateArray().Any(f => Text(f, "media_type") == "video" &&
                f.TryGetProperty("best_effort_timestamp", out var pts) && pts.GetInt64() == 0))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportInvalidFirstFrame"));
        }
        var picture = video[0];
        var hevc = codec == VideoCodec.Hevc;
        if (Text(picture, "codec_name") != (hevc ? "hevc" : "h264") ||
            Text(picture, "codec_tag_string") != (hevc ? "hvc1" : "avc1") ||
            picture.GetProperty("width").GetInt32() != document.Width ||
            picture.GetProperty("height").GetInt32() != document.Height ||
            Text(picture, "pix_fmt") != "yuv420p" || Text(picture, "color_space") != "bt709" ||
            Text(picture, "color_transfer") != "bt709" || Text(picture, "color_primaries") != "bt709" ||
            Text(picture, "color_range") != "tv" || !TimeMatches(picture, "start_time", 0, .000001) ||
            !long.TryParse(Text(picture, "nb_frames"), out var frames) || frames != count ||
            !RateMatches(Text(picture, "avg_frame_rate"), document.FrameRate))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportVideoMismatch"));
        }
        if (sound.Length == 1 && (Text(sound[0], "codec_name") != "aac" ||
            !int.TryParse(Text(sound[0], "sample_rate"), out var rate) || rate <= 0 ||
            !TimeMatches(sound[0], "start_time", 0, 1d / rate) ||
            !TimeMatches(sound[0], "duration", audio.Duration, .001 + 1d / rate)))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportAudioMismatch"));
        }
        var markers = result.RootElement.GetProperty("chapters");
        if (markers.GetArrayLength() != chapters.Length)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportChapterCountMismatch"));
        }
        for (var i = 0; i < chapters.Length; ++i)
        {
            var chapter = chapters[i];
            var actual = markers[i];
            var start = TimeMatches(actual, "start_time", chapter.Start / 1000d, .001);
            var end = TimeMatches(actual, "end_time", chapter.End / 1000d, .001);
            // ffprobe 优先读取 QuickTime 章节轨。首章可能从零显示，单章时长度仍为原区间长度。
            if (i == 0 && chapter.Start > 0 && TimeMatches(actual, "start_time", 0, .001))
            {
                start = true;
                end |= chapters.Length == 1 && TimeMatches(actual, "end_time", (chapter.End - chapter.Start) / 1000d, .001);
            }
            if (Text(actual.GetProperty("tags"), "title") != chapter.Title || !start || !end)
            {
                throw new InvalidDataException(LanguageCatalog.Format("ExportChapterMismatch", i + 1));
            }
        }
    }

    private static bool RateMatches(string? value, FrameRate fps)
    {
        return value?.Split('/') is [var top, var bottom] &&
            int.TryParse(top, out var numerator) && int.TryParse(bottom, out var denominator) &&
            numerator > 0 && denominator > 0 && (long)numerator * fps.Denominator == (long)denominator * fps.Numerator;
    }

    private static bool TimeMatches(JsonElement stream, string property, double expected, double tolerance)
    {
        return double.TryParse(Text(stream, property), CultureInfo.InvariantCulture, out var value) &&
            Math.Abs(value - expected) <= tolerance;
    }

    private static string? Text(JsonElement parent, string field) =>
        parent.TryGetProperty(field, out var value) ? value.GetString() : null;
}
