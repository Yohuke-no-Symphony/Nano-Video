using System.Diagnostics;
using System.Globalization;

namespace VisualMusic.Media;

/// <summary>播放素材或时间线混音，有声时跟随音频设备，无声时使用单调时钟。</summary>
public sealed class AudioPlayer : IDisposable
{
    private readonly object gate = new();
    private readonly string? audioDriver;
    private Process? active;
    private string? source;
    private AudioMix? mix;
    private double end = double.PositiveInfinity;
    private string? error;
    private double position;
    private long? tick;
    private bool disposed;

    public AudioPlayer(string? audioDriver = null)
    {
        this.audioDriver = audioDriver;
    }

    public bool IsPlaying
    {
        get
        {
            lock (gate)
            {
                return active is not null || tick.HasValue && PositionSeconds < end;
            }
        }
    }

    public string? Error
    {
        get
        {
            lock (gate)
            {
                return error;
            }
        }
    }

    public double PositionSeconds
    {
        get
        {
            lock (gate)
            {
                if (tick is not { } timestamp)
                {
                    return position;
                }
                var elapsed = Stopwatch.GetElapsedTime(timestamp).TotalSeconds;
                return Math.Min(end, position + (active == null ? elapsed : Math.Min(0.05, elapsed)));
            }
        }
    }

    public void Play(string path, double seconds = 0)
    {
        ValidatePosition(seconds);
        var absolute = Path.GetFullPath(path);
        if (!File.Exists(absolute))
        {
            throw new FileNotFoundException("找不到要播放的音频。", absolute);
        }
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Pause();
            source = absolute;
            mix = null;
            end = double.PositiveInfinity;
            position = seconds;
            Resume();
        }
    }

    /// <summary>从时间线的绝对位置开始播放，直到指定范围结束。</summary>
    public void Play(AudioMix audio, double seconds, double endSeconds)
    {
        ArgumentNullException.ThrowIfNull(audio);
        ValidatePosition(seconds);
        ValidatePosition(endSeconds);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Pause();
            source = null;
            mix = audio;
            end = endSeconds;
            position = Math.Min(seconds, end);
            Resume();
        }
    }

    public void Resume()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (IsPlaying || source is null && mix is null || position >= end)
            {
                return;
            }
            error = null;
            if (mix is { HasAudio: false })
            {
                tick = Stopwatch.GetTimestamp();
                return;
            }
            var start = new ProcessStartInfo(MediaTools.Resolve("ffplay"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                RedirectStandardInput = mix != null,
                ArgumentList =
                {
                    "-hide_banner", "-loglevel", "error", "-stats", "-nodisp", "-autoexit", "-vn", "-sn",
                    "-sync", "audio"
                }
            };
            string[] input = mix == null
                ? ["-ss", position.ToString("R", CultureInfo.InvariantCulture), "-i", source!]
                : ["-f", "f32le", "-sample_rate", AudioMix.SAMPLE_RATE.ToString(CultureInfo.InvariantCulture),
                    "-ch_layout", "stereo", "-i", "pipe:0"];
            foreach (var argument in input)
            {
                start.ArgumentList.Add(argument);
            }
            if (audioDriver is not null)
            {
                start.Environment["SDL_AUDIODRIVER"] = audioDriver;
            }
            active = Process.Start(start) ?? throw new IOException("无法启动 ffplay。");
            _ = ObserveAsync(active, mix, position, end);
        }
    }

    public void Seek(double seconds)
    {
        ValidatePosition(seconds);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var playing = IsPlaying;
            Pause();
            position = Math.Min(seconds, end);
            if (playing)
            {
                Resume();
            }
        }
    }

    public void Pause()
    {
        lock (gate)
        {
            position = PositionSeconds;
            tick = null;
            if (active is { } process)
            {
                active = null;
                MediaTools.Stop(process);
            }
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            Pause();
            position = 0;
            source = null;
            mix = null;
            end = double.PositiveInfinity;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            disposed = true;
            Stop();
        }
    }

    private static async Task<string?> FeedAsync(Stream stream, AudioMix mix, double start, double duration)
    {
        try
        {
            await using (stream.ConfigureAwait(false))
            {
                await mix.WriteAsync(stream, start, duration).ConfigureAwait(false);
            }
            return null;
        }
        catch (Exception exception) when (exception is IOException or ObjectDisposedException)
        {
            return exception.Message;
        }
    }

    private async Task ObserveAsync(Process process, AudioMix? audio, double start, double endSeconds)
    {
        var feed = audio == null ? null : Task.Run(() =>
            FeedAsync(process.StandardInput.BaseStream, audio, start, endSeconds - start));
        string? message = null;
        try
        {
            while (await process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
            {
                var split = line.IndexOf(" M-A:", StringComparison.Ordinal);
                if (split < 0)
                {
                    if (!line.Contains("fd=", StringComparison.Ordinal) && line.Trim() is not ("" or "\x1b[2K"))
                    {
                        message = line.Trim();
                    }
                    continue;
                }
                if (double.TryParse(line.AsSpan(0, split), NumberStyles.Float, CultureInfo.InvariantCulture, out var clock)
                    && double.IsFinite(clock))
                {
                    lock (gate)
                    {
                        if (active == process)
                        {
                            var timeline = audio == null ? clock : start + clock;
                            position = Math.Clamp(timeline, position, endSeconds);
                            tick = Stopwatch.GetTimestamp();
                        }
                    }
                }
            }
            await process.WaitForExitAsync().ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                message ??= $"ffplay 退出，错误码 {process.ExitCode}。";
            }
        }
        catch (IOException exception)
        {
            message = exception.Message;
        }
        finally
        {
            if (feed != null)
            {
                var failure = await feed.ConfigureAwait(false);
                message ??= failure;
            }
            lock (gate)
            {
                if (active == process)
                {
                    error = message ?? (tick is null && audio == null ? "未收到 ffplay 音频时钟。" : null);
                    position = audio != null && error == null ? endSeconds : PositionSeconds;
                    tick = null;
                    active = null;
                }
            }
            process.Dispose();
        }
    }

    private static void ValidatePosition(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
    }
}
