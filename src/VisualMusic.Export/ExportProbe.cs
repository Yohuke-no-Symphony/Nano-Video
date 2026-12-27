using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace VisualMusic.Export;

internal static class ExportProbe
{
    internal static async Task<double?> CopyDurationAsync(string ffprobe, string audio, double duration,
        CancellationToken token)
    {
        var start = StartInfo(ffprobe, [
            "-v", "error", "-select_streams", "a:0", "-show_entries",
            "stream=codec_name,codec_tag_string,sample_rate,duration,start_time:format=format_name",
            "-of", "json", audio
        ]);
        var output = await ReadAsync(start, token).ConfigureAwait(false);
        if (output == null)
        {
            return null;
        }
        using var document = JsonDocument.Parse(output);
        var root = document.RootElement;
        if (!root.TryGetProperty("streams", out var streams) || streams.GetArrayLength() == 0)
        {
            throw new InvalidDataException("主音轨文件中没有音频流。");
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

    internal static async Task<bool> CanEncodeAsync(string ffmpeg, string codec, string size, CancellationToken token)
    {
        var start = StartInfo(ffmpeg, [
            "-nostdin", "-loglevel", "error", "-f", "lavfi", "-i", $"color=black:s={size}",
            "-frames:v", "1", "-c:v", codec, "-pix_fmt", "nv12", "-f", "null", "-"
        ]);
        return await ReadAsync(start, token).ConfigureAwait(false) != null;
    }

    internal static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(true);
            }
        }
        catch (InvalidOperationException) when (process.HasExited)
        {
        }
    }

    private static string? Text(JsonElement parent, string field) =>
        parent.TryGetProperty(field, out var value) ? value.GetString() : null;

    private static ProcessStartInfo StartInfo(string executable, string[] arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }
        return start;
    }

    private static async Task<string?> ReadAsync(ProcessStartInfo start, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var process = Process.Start(start) ?? throw new IOException($"无法启动 {start.FileName}。");
        using var stop = token.Register(() => Stop(process));
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync().ConfigureAwait(false);
        await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        return process.ExitCode == 0 ? await stdout.ConfigureAwait(false) : null;
    }
}
