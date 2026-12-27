using System.Diagnostics;
using System.Globalization;

namespace VisualMusic.Media;

/// <summary>播放原始音轨，跟随 ffplay 报告的音频设备时钟。</summary>
public sealed class AudioPlayer : IDisposable
{
    private readonly object gate = new();
    private readonly string? audioDriver;
    private Process? active;
    private string? source;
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
                return active is not null;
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
                // ffplay 约每 30 ms 报告一次时钟，设备阻塞时不能让画面无限前进。
                return tick is { } timestamp ? position + Math.Min(0.05, Stopwatch.GetElapsedTime(timestamp).TotalSeconds) : position;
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
            position = seconds;
            Resume();
        }
    }

    public void Resume()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (active is not null || source is null)
            {
                return;
            }
            var start = new ProcessStartInfo(MediaTools.Resolve("ffplay"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true,
                ArgumentList =
                {
                    "-hide_banner", "-loglevel", "error", "-stats", "-nodisp", "-autoexit", "-vn", "-sn",
                    "-sync", "audio", "-ss", position.ToString("R", CultureInfo.InvariantCulture), "-i", source
                }
            };
            if (audioDriver is not null)
            {
                start.Environment["SDL_AUDIODRIVER"] = audioDriver;
            }
            error = null;
            active = Process.Start(start) ?? throw new IOException("无法启动 ffplay。");
            _ = ObserveAsync(active);
        }
    }

    public void Seek(double seconds)
    {
        ValidatePosition(seconds);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            var playing = active is not null;
            Pause();
            position = seconds;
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
                if (!process.HasExited)
                {
                    process.Kill();
                }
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

    private async Task ObserveAsync(Process process)
    {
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
                            position = Math.Max(position, clock);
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
            lock (gate)
            {
                if (active == process)
                {
                    error = message ?? (tick is null ? "未收到 ffplay 音频时钟。" : null);
                    position = PositionSeconds;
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
