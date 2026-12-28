using System.Diagnostics;
using NanoVideo.Localization;
using NanoVideo.Media.Interop;

namespace NanoVideo.Media;

/// <summary>播放素材或时间线混音，有声时跟随音频设备，无声时使用单调时钟。</summary>
public sealed class AudioPlayer : IDisposable
{
    private readonly object gate = new();
    private readonly Func<IAudioOutput> createDevice;
    private CancellationTokenSource? cancellation;
    private Task? playback;
    private string? source;
    private AudioMix? mix;
    private double end = double.PositiveInfinity;
    private string? error;
    private double position;
    private long? tick;
    private bool disposed;

    public AudioPlayer() : this(static () => new SystemAudioOutput())
    {
    }

    internal AudioPlayer(Func<IAudioOutput> createDevice)
    {
        this.createDevice = createDevice;
    }

    public bool IsPlaying
    {
        get
        {
            lock (gate)
            {
                return playback is { IsCompleted: false } || tick.HasValue && PositionSeconds < end;
            }
        }
    }

    public string? Error
    {
        get
        {
            lock (gate)
            {
                return Volatile.Read(ref error);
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
                    return Volatile.Read(ref position);
                }
                var elapsed = Stopwatch.GetElapsedTime(timestamp).TotalSeconds;
                return Math.Min(end, position + elapsed);
            }
        }
    }

    public void Play(string path, double seconds = 0)
    {
        ValidatePosition(seconds);
        var absolute = Path.GetFullPath(path);
        if (!File.Exists(absolute))
        {
            throw new FileNotFoundException(LanguageCatalog.Get("MediaPlaybackAudioMissing"), absolute);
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
            cancellation?.Dispose();
            cancellation = new();
            var token = cancellation.Token;
            var start = position;
            playback = Task.Run(() => Pump(start, token));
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
            if (tick.HasValue)
            {
                position = PositionSeconds;
                tick = null;
            }
            if (cancellation != null)
            {
                cancellation.Cancel();
                playback!.GetAwaiter().GetResult();
                cancellation.Dispose();
                cancellation = null;
                playback = null;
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

    private void Pump(double start, CancellationToken token)
    {
        try
        {
            const int RATE = AudioMix.SAMPLE_RATE;
            const int QUEUE_TARGET = 9600;
            const int BLOCK = 4096;
            var first = checked((long)Math.Round(start * RATE));
            var limit = mix == null ? long.MaxValue : checked((long)Math.Round((end - start) * RATE));
            using var decoder = source == null ? null : new NativeAudioDecoder(source, stereo: true);
            using var interrupt = decoder == null ? default : token.Register(decoder.Cancel);
            decoder?.Open(RATE, first);
            token.ThrowIfCancellationRequested();
            using var output = createDevice();
            var samples = new float[BLOCK * 2];
            var submitted = 0L;
            var started = false;
            while (true)
            {
                if (token.IsCancellationRequested && started)
                {
                    output.Pause(true);
                }
                var (played, queued) = output.ReadClock();
                Volatile.Write(ref position, Math.Min(end, start + played / (double)RATE));
                if (token.IsCancellationRequested)
                {
                    return;
                }
                if (submitted >= limit && queued == 0)
                {
                    if (mix != null)
                    {
                        Volatile.Write(ref position, end);
                    }
                    return;
                }
                var frames = (int)Math.Min(limit - submitted, Math.Min(BLOCK, QUEUE_TARGET - queued));
                if (frames > 0 && (!started || frames >= 512 || submitted + frames == limit))
                {
                    var block = samples.AsSpan(0, frames * 2);
                    if (decoder == null)
                    {
                        mix!.Read(first + submitted, block);
                    }
                    else
                    {
                        frames = decoder.Read(block) / 2;
                        if (frames == 0)
                        {
                            limit = submitted;
                            continue;
                        }
                    }
                    output.Write(block[..(frames * 2)]);
                    submitted += frames;
                    continue;
                }
                if (!started)
                {
                    output.Pause(false);
                    started = true;
                }
                token.WaitHandle.WaitOne(5);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Volatile.Write(ref error, exception.Message);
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
