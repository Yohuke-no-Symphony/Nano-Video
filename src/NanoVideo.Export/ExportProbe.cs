using System.Globalization;
using System.Text.Json;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Export;

internal static class ExportProbe
{
    internal static async Task<PreparedAudio?> CopySourceAsync(string ffprobe, string audio, double duration, VideoContainer container,
        CancellationToken token)
    {
        var output = await ExportTool.RunAsync(ffprobe, [
            "-v", "error", "-select_streams", "a:0", "-show_entries",
            "stream=codec_name,codec_tag_string,sample_rate,duration,start_time:format=format_name:packet_side_data=skip_samples",
            "-read_intervals", "%+#1",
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
            !int.TryParse(Text(stream, "sample_rate"), out var rate) || rate <= 0 ||
            !double.TryParse(Text(stream, "start_time"), CultureInfo.InvariantCulture, out var startTime) ||
            !double.TryParse(Text(stream, "duration"), CultureInfo.InvariantCulture, out var length))
        {
            return null;
        }
        if (length <= 0 || Math.Abs(startTime) >= 1d / rate)
        {
            return null;
        }
        var codec = Text(stream, "codec_name");
        var source = Text(format, "format_name");
        if (codec == "opus" && source == "ogg" && container != VideoContainer.Mov &&
            root.TryGetProperty("packets", out var packets) && packets.GetArrayLength() > 0 &&
            packets[0].TryGetProperty("side_data_list", out var sideData))
        {
            // The Ogg granule position includes the first packet's pre-skip.
            foreach (var entry in sideData.EnumerateArray())
            {
                if (entry.TryGetProperty("skip_samples", out var skip) && skip.TryGetInt32(out var delay) &&
                    Math.Abs((length - duration) * rate - delay) <= 1)
                {
                    return new(audio, duration, codec);
                }
            }
        }
        // The decode cache may include padding from the last packet. Mux the container's valid playback interval and retain leading preroll.
        var padding = (duration - length) * rate;
        return codec == "aac" && container != VideoContainer.WebM && source?.Split(',').Contains("mp4") == true &&
            Text(stream, "codec_tag_string") == "mp4a" && padding is >= -1 and <= 1024
            ? new(audio, length, codec) : null;
    }

    internal static async Task VerifyAsync(string probe, string path, ProjectDocument document, VideoExportSettings settings,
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
        var codec = VideoExportCapabilities.Get(settings.Codec);
        var iso = settings.Container is VideoContainer.Mp4 or VideoContainer.Mov;
        var pixels = Text(picture, "pix_fmt") ?? "";
        var validPixels = codec.ProRes
            ? pixels.StartsWith(settings.Alpha ? "yuva444p" : "yuv444p", StringComparison.Ordinal)
            : pixels == "yuv420p";
        // Matroska stores millisecond timestamps and may omit frame counts and per-stream durations.
        // The native muxer checks the packet sequence and rescaled time base for these containers.
        if (Text(picture, "codec_name") != codec.Name || iso && Text(picture, "codec_tag_string") != codec.Tag ||
            picture.GetProperty("width").GetInt32() != document.Width ||
            picture.GetProperty("height").GetInt32() != document.Height || !validPixels ||
            Text(picture, "color_space") != "bt709" || Text(picture, "color_transfer") != "bt709" ||
            Text(picture, "color_primaries") != "bt709" || Text(picture, "color_range") != "tv" ||
            !TimeMatches(picture, "start_time", 0, .000001) ||
            iso && (!long.TryParse(Text(picture, "nb_frames"), out var frames) || frames != count) ||
            !RateMatches(Text(picture, "avg_frame_rate"), document.FrameRate))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ExportVideoMismatch"));
        }
        if (sound.Length == 1 && (Text(sound[0], "codec_name") != audio.Codec ||
            !int.TryParse(Text(sound[0], "sample_rate"), out var rate) || rate <= 0 ||
            iso && (!TimeMatches(sound[0], "start_time", 0, 1d / rate) ||
                !TimeMatches(sound[0], "duration", audio.Duration, .001 + 1d / rate))))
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
            // ffprobe prefers QuickTime chapter tracks. The first chapter may appear to start at zero, but a single chapter retains its original duration.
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
