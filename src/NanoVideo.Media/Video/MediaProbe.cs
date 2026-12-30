using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using NanoVideo.Localization;

namespace NanoVideo.Media;

/// <summary>Probe audio and video streams for import and playback, excluding embedded cover art.</summary>
public static class MediaProbe
{
    /// <summary>Probe the first playable video and audio streams, preferring the video stream's own duration.</summary>
    public static async Task<MediaInfo> ReadAsync(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var input = Path.GetFullPath(path);
        if (!File.Exists(input))
        {
            throw new FileNotFoundException(LanguageCatalog.Get("MediaFileMissing"), input);
        }
        var start = new ProcessStartInfo(MediaTools.Resolve("ffprobe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList =
            {
                "-v", "error", "-show_entries",
                "format=duration,start_time:stream=index,codec_type,duration,start_time,width,height,avg_frame_rate,sample_rate,channels:stream_disposition=attached_pic:stream_side_data=rotation",
                "-of", "json", input
            }
        };
        using var process = Process.Start(start)
            ?? throw new IOException(LanguageCatalog.Format("MediaToolStartFailed", "ffprobe"));
        using var stop = token.Register(() => MediaTools.Stop(process));
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        await Task.WhenAll(output, errors).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
        {
            var detail = (await errors.ConfigureAwait(false)).Trim();
            throw new InvalidDataException(LanguageCatalog.Format("MediaProbeFailed", detail));
        }
        using var json = JsonDocument.Parse(await output.ConfigureAwait(false));
        var root = json.RootElement;
        var streamIndex = -1;
        var width = 0;
        var height = 0;
        var audio = false;
        var sampleRate = 0;
        var channels = 0;
        var frameRate = 0d;
        var angle = 0;
        var duration = 0d;
        var videoDuration = 0d;
        var format = root.GetProperty("format");
        var origin = Start(format) ?? 0;
        var videoStart = origin;
        var audioStart = origin;
        foreach (var stream in root.GetProperty("streams").EnumerateArray())
        {
            var type = stream.GetProperty("codec_type").GetString();
            if (type == "audio" && !audio)
            {
                audio = true;
                if (stream.TryGetProperty("sample_rate", out var rate))
                {
                    int.TryParse(rate.GetString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out sampleRate);
                }
                if (stream.TryGetProperty("channels", out var channelCount))
                {
                    channelCount.TryGetInt32(out channels);
                }
                duration = Duration(stream);
                audioStart = Start(stream) ?? origin;
            }
            if (type != "video" || streamIndex >= 0 ||
                stream.TryGetProperty("disposition", out var flags) &&
                flags.TryGetProperty("attached_pic", out var cover) && cover.GetInt32() != 0)
            {
                continue;
            }
            streamIndex = stream.GetProperty("index").GetInt32();
            width = stream.GetProperty("width").GetInt32();
            height = stream.GetProperty("height").GetInt32();
            videoDuration = Duration(stream);
            if (stream.TryGetProperty("avg_frame_rate", out var average) &&
                average.GetString()?.Split('/') is [var numerator, var denominator] &&
                int.TryParse(numerator, NumberStyles.Integer, CultureInfo.InvariantCulture, out var frames) &&
                int.TryParse(denominator, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds) &&
                frames > 0 && seconds > 0)
            {
                frameRate = (double)frames / seconds;
            }
            videoStart = Start(stream) ?? origin;
            if (stream.TryGetProperty("side_data_list", out var metadata))
            {
                foreach (var entry in metadata.EnumerateArray())
                {
                    if (entry.TryGetProperty("rotation", out var rotation))
                    {
                        if (!rotation.TryGetInt32(out angle) || angle % 90 != 0)
                        {
                            throw new InvalidDataException(LanguageCatalog.Get("MediaInvalidRotation"));
                        }
                        angle = (angle % 360 + 360) % 360;
                        if (angle is 90 or 270)
                        {
                            (width, height) = (height, width);
                        }
                        break;
                    }
                }
            }
        }
        if (streamIndex >= 0)
        {
            duration = videoDuration;
        }
        if (duration == 0)
        {
            duration = Duration(format) - (videoStart - origin);
        }
        if (duration <= 0 || streamIndex < 0 && !audio)
        {
            throw new InvalidDataException(LanguageCatalog.Get("MediaInvalidStreamDuration"));
        }
        return new(duration, width, height, audio, streamIndex)
        {
            Rotation = angle,
            FrameRate = frameRate,
            SampleRate = sampleRate,
            Channels = channels,
            VideoStartSeconds = videoStart - origin,
            AudioOffsetSeconds = audio && streamIndex >= 0 ? audioStart - videoStart : 0
        };
    }

    private static double? Start(JsonElement source) =>
        source.TryGetProperty("start_time", out var value) &&
        double.TryParse(value.GetString(), CultureInfo.InvariantCulture, out var seconds) &&
        double.IsFinite(seconds) ? seconds : null;

    private static double Duration(JsonElement source) =>
        source.TryGetProperty("duration", out var value) &&
        double.TryParse(value.GetString(), CultureInfo.InvariantCulture, out var time) &&
        double.IsFinite(time) && time > 0 ? time : 0;
}
