using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace VisualMusic.Media;

/// <summary>获取导入和播放所需的音视频流信息，排除音频封面。</summary>
public static class MediaProbe
{
    /// <summary>读取首个可播放视频流及音频流信息，优先使用视频自身的时长。</summary>
    public static async Task<MediaInfo> ReadAsync(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        var input = Path.GetFullPath(path);
        if (!File.Exists(input))
        {
            throw new FileNotFoundException("媒体文件不存在。", input);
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
                "format=duration:stream=index,codec_type,duration,width,height:stream_disposition=attached_pic:stream_side_data=rotation",
                "-of", "json", input
            }
        };
        using var process = Process.Start(start) ?? throw new IOException("无法启动 ffprobe。");
        using var stop = token.Register(() => MediaTools.Stop(process));
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        await Task.WhenAll(output, errors).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
        {
            throw new InvalidDataException($"无法读取媒体信息。{(await errors.ConfigureAwait(false)).Trim()}");
        }
        using var json = JsonDocument.Parse(await output.ConfigureAwait(false));
        var root = json.RootElement;
        var streamIndex = -1;
        var width = 0;
        var height = 0;
        var audio = false;
        var duration = 0d;
        var videoDuration = 0d;
        foreach (var stream in root.GetProperty("streams").EnumerateArray())
        {
            var type = stream.GetProperty("codec_type").GetString();
            if (type == "audio" && !audio)
            {
                audio = true;
                duration = Duration(stream);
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
            if (stream.TryGetProperty("side_data_list", out var metadata))
            {
                foreach (var entry in metadata.EnumerateArray())
                {
                    if (entry.TryGetProperty("rotation", out var rotation) && Math.Abs(rotation.GetDouble() % 180) == 90)
                    {
                        (width, height) = (height, width);
                        break;
                    }
                }
            }
        }
        if (streamIndex >= 0)
        {
            duration = videoDuration;
        }
        if (duration == 0 && root.TryGetProperty("format", out var format))
        {
            duration = Duration(format);
        }
        if (duration == 0 || streamIndex < 0 && !audio)
        {
            throw new InvalidDataException("未找到具有有效时长的视频或音频流。");
        }
        return new(duration, width, height, audio, streamIndex);
    }

    private static double Duration(JsonElement source) =>
        source.TryGetProperty("duration", out var value) &&
        double.TryParse(value.GetString(), CultureInfo.InvariantCulture, out var time) &&
        double.IsFinite(time) && time > 0 ? time : 0;
}
