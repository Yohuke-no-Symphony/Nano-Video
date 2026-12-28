using System.Diagnostics;
using System.Globalization;
using System.Threading.Channels;

namespace VisualMusic.Media;

/// <summary>保持连续的 FFmpeg 解码会话，按帧匹配原始像素和显示时间戳。</summary>
internal sealed class VideoDecoder : IDisposable
{
    private readonly Process process;
    private readonly Task<string?> log;
    private readonly Channel<double> timestamps = Channel.CreateUnbounded<double>(new()
    {
        SingleReader = true,
        SingleWriter = true
    });
    private readonly MediaInfo info;

    internal VideoDecoder(string path, MediaInfo info, double seek)
    {
        this.info = info;
        var start = new ProcessStartInfo(MediaTools.Resolve("ffmpeg"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            ArgumentList =
            {
                "-nostdin", "-hide_banner", "-nostats", "-loglevel", "info", "-xerror",
                "-copyts", "-start_at_zero", "-threads", "2"
            }
        };
        if (seek > 0)
        {
            start.ArgumentList.Add("-ss");
            var before = Math.Floor(seek * 1_000_000) / 1_000_000d;
            start.ArgumentList.Add(before.ToString("F6", CultureInfo.InvariantCulture));
            start.ArgumentList.Add("-noaccurate_seek");
        }
        foreach (var option in new[]
        {
            "-i", path, "-map", $"0:{info.VideoStreamIndex}", "-an", "-sn", "-dn",
            "-vf", $"scale={info.Width}:{info.Height},format=bgra,showinfo=checksum=0",
            "-fps_mode", "passthrough", "-threads", "1", "-f", "rawvideo", "pipe:1"
        })
        {
            start.ArgumentList.Add(option);
        }
        process = Process.Start(start) ?? throw new IOException("无法启动视频解码进程。");
        log = ReadTimestampsAsync();
    }

    internal async Task<VideoFrame?> NextAsync(CancellationToken token)
    {
        using var stop = token.Register(() => MediaTools.Stop(process));
        var buffer = GC.AllocateUninitializedArray<byte>(checked(info.Width * info.Height * 4));
        var stream = process.StandardOutput.BaseStream;
        var length = await stream.ReadAtLeastAsync(buffer, buffer.Length, false, token).ConfigureAwait(false);
        token.ThrowIfCancellationRequested();
        if (length == 0)
        {
            await process.WaitForExitAsync(token).ConfigureAwait(false);
            var message = await log.ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                throw new InvalidDataException($"视频解码失败。{message}");
            }
            return null;
        }
        if (length != buffer.Length)
        {
            throw new EndOfStreamException("视频像素数据不完整。");
        }
        var seconds = await timestamps.Reader.ReadAsync(token).ConfigureAwait(false);
        return new(info.Width, info.Height, seconds, buffer);
    }

    private async Task<string?> ReadTimestampsAsync()
    {
        string? message = null;
        const string TIME_BASE = "config in time_base:";
        var numerator = 0;
        var denominator = 0;
        try
        {
            while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                if (!line.StartsWith("[Parsed_showinfo_", StringComparison.Ordinal))
                {
                    if (line.Contains("error", StringComparison.OrdinalIgnoreCase) ||
                        line.Contains("invalid", StringComparison.OrdinalIgnoreCase))
                    {
                        message = line;
                    }
                    continue;
                }
                var config = line.IndexOf(TIME_BASE, StringComparison.Ordinal);
                if (config >= 0)
                {
                    var ratio = line.AsSpan(config + TIME_BASE.Length).TrimStart();
                    var slash = ratio.IndexOf('/');
                    var end = ratio.IndexOf(',');
                    if (slash <= 0 || end <= slash ||
                        !int.TryParse(ratio[..slash], CultureInfo.InvariantCulture, out numerator) ||
                        !int.TryParse(ratio[(slash + 1)..end], CultureInfo.InvariantCulture, out denominator) ||
                        numerator <= 0 || denominator <= 0)
                    {
                        throw new InvalidDataException("视频时间基无效。");
                    }
                    continue;
                }
                var pos = line.IndexOf(" pts:", StringComparison.Ordinal);
                if (pos < 0)
                {
                    continue;
                }
                var pts = line.AsSpan(pos + 5).TrimStart();
                var separator = pts.IndexOf(' ');
                if (denominator <= 0 || separator < 1 ||
                    !long.TryParse(pts[..separator], NumberStyles.Integer, CultureInfo.InvariantCulture, out var time))
                {
                    throw new InvalidDataException("视频显示时间戳无效。");
                }
                timestamps.Writer.TryWrite(time * (double)numerator / denominator);
            }
        }
        catch (Exception exception)
        {
            MediaTools.Stop(process);
            timestamps.Writer.TryComplete(exception);
            return exception.Message;
        }
        timestamps.Writer.TryComplete();
        return message;
    }

    public void Dispose()
    {
        MediaTools.Stop(process);
        process.WaitForExit();
        log.GetAwaiter().GetResult();
        process.Dispose();
    }
}
