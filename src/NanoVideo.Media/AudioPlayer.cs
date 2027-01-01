using System.Diagnostics;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Media.Interop;

namespace NanoVideo.Media;

/// <summary>Play a source or timeline mix on the audio device clock, falling back to a monotonic clock for silent playback.</summary>
public sealed class AudioPlayer : IDisposable
{
    private readonly object gate = new();
    private readonly Lock clockGate = new();
    private readonly Func<IAudioOutput> createDevice;
    private IAudioOutput? activeOutput;
    private IAudioOutput? gainOutput;
    private double volume = 1;
    private long playedFrames;
    private int queuedFrames;
    private long emptyTransitions;
    private double outputStart;
    private CancellationTokenSource? cancellation;
    private Task? playback;
    private string? source;
    private double sourceOffset;
    private AudioSampleReader? reader;
    private bool silent;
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

    public double Volume
    {
        get
        {
            lock (clockGate)
            {
                return volume;
            }
        }
        set
        {
            if (!double.IsFinite(value) || value is < 0 or > 1)
            {
                throw new ArgumentOutOfRangeException(nameof(value));
            }
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                try
                {
                    lock (clockGate)
                    {
                        volume = value;
                        if (gainOutput is not null && cancellation is { IsCancellationRequested: false })
                        {
                            gainOutput.Gain = (float)value;
                        }
                    }
                }
                catch (IOException exception)
                {
                    Volatile.Write(ref error, exception.Message);
                    cancellation?.Cancel();
                }
            }
        }
    }

    public bool IsPlaying
    {
        get
        {
            lock (gate)
            {
                return playback is { IsCompleted: false } && cancellation is { IsCancellationRequested: false } ||
                    tick.HasValue && PositionSeconds < end;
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

    // Snapshot the existing clock reads. An empty application queue is not proof of a hardware underrun.
    public (long Played, int Queued, long EmptyTransitions)? QueueSample
    {
        get
        {
            lock (clockGate)
            {
                return activeOutput is null ? null : (playedFrames, queuedFrames, emptyTransitions);
            }
        }
    }

    public VideoTime PositionSeconds
    {
        get
        {
            lock (gate)
            {
                if (tick is not { } timestamp)
                {
                    // The clock can advance between fills. Serialize queries with disposal and release this lock before waiting for the pump to pause.
                    lock (clockGate)
                    {
                        if (activeOutput != null && cancellation is { IsCancellationRequested: false })
                        {
                            try
                            {
                                ReadPosition(activeOutput, outputStart);
                            }
                            catch (IOException)
                            {
                                // The playback thread reports disconnects. Keep the last known position for this frame.
                            }
                        }
                    }
                    return Volatile.Read(ref position);
                }
                var elapsed = Stopwatch.GetElapsedTime(timestamp).TotalSeconds;
                return Math.Min(end, position + elapsed);
            }
        }
    }

    public void Play(string path, VideoTime seconds = default) => Play(path, seconds, double.PositiveInfinity, 0);

    /// <summary>Stream against the source clock, padding unavailable samples with silence up to the requested end.</summary>
    public void Play(string path, VideoTime seconds, VideoTime endSeconds, VideoTime audioOffsetSeconds)
    {
        ValidatePosition(seconds);
        if (endSeconds != double.PositiveInfinity)
        {
            ValidatePosition(endSeconds);
        }
        if (!double.IsFinite(audioOffsetSeconds))
        {
            throw new ArgumentOutOfRangeException(nameof(audioOffsetSeconds));
        }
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
            sourceOffset = audioOffsetSeconds;
            reader = null;
            silent = false;
            end = endSeconds;
            position = Math.Min(seconds, end);
            Resume();
        }
    }

    /// <summary>Play from an absolute timeline position to the end of the requested range.</summary>
    public void Play(AudioMix audio, VideoTime seconds, VideoTime endSeconds)
    {
        ArgumentNullException.ThrowIfNull(audio);
        Play(audio.Read, seconds, endSeconds, !audio.HasAudio);
    }

    /// <summary>Stream an audition on the same device clock while the reader fills blocks in the background.</summary>
    public void Play(AudioSampleReader reader, VideoTime seconds, VideoTime endSeconds) =>
        Play(reader, seconds, endSeconds, false);

    private void Play(AudioSampleReader read, double seconds, double endSeconds, bool silent)
    {
        ArgumentNullException.ThrowIfNull(read);
        ValidatePosition(seconds);
        ValidatePosition(endSeconds);
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            Pause();
            source = null;
            sourceOffset = 0;
            reader = read;
            this.silent = silent;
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
            if (IsPlaying || source is null && reader is null || position >= end)
            {
                return;
            }
            error = null;
            if (silent)
            {
                tick = Stopwatch.GetTimestamp();
                return;
            }
            // A synchronous caller can resume before an earlier asynchronous stop has drained.
            Pause();
            cancellation = new();
            var token = cancellation.Token;
            var start = position;
            playback = Task.Run(() => Pump(start, token));
        }
    }

    public void Seek(VideoTime seconds)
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

    /// <summary>Request a stop immediately. Await completion before using the final device position or restarting.</summary>
    public Task PauseAsync()
    {
        lock (gate)
        {
            if (tick.HasValue)
            {
                position = PositionSeconds;
                tick = null;
            }
            cancellation?.Cancel();
            return playback ?? Task.CompletedTask;
        }
    }

    public void Pause()
    {
        lock (gate)
        {
            PauseAsync().GetAwaiter().GetResult();
            cancellation?.Dispose();
            cancellation = null;
            playback = null;
        }
    }

    public void Stop()
    {
        lock (gate)
        {
            Pause();
            position = 0;
            source = null;
            reader = null;
            silent = false;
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

    private int ReadPosition(IAudioOutput output, double start)
    {
        var (played, queued) = output.ReadClock();
        var seconds = Math.Min(end, start + played / (double)AudioMix.SAMPLE_RATE);
        if (queued == 0 && queuedFrames > 0 && activeOutput is not null && seconds < end)
        {
            ++emptyTransitions;
        }
        playedFrames = played;
        queuedFrames = queued;
        Volatile.Write(ref position, seconds);
        return queued;
    }

    private void Pump(double start, CancellationToken token)
    {
        IAudioOutput? output = null;
        try
        {
            const int RATE = AudioMix.SAMPLE_RATE;
            const int QUEUE_TARGET = 9600;
            const int BLOCK = 4096;
            var first = checked((long)Math.Round((start - sourceOffset) * RATE));
            var bounded = double.IsFinite(end);
            var limit = bounded ? checked((long)Math.Round((end - start) * RATE)) : long.MaxValue;
            using var decoder = source == null ? null : new NativeAudioDecoder(source, stereo: true);
            using var interrupt = decoder == null ? default : token.Register(decoder.Cancel);
            decoder?.Open(RATE, Math.Max(first, 0));
            token.ThrowIfCancellationRequested();
            output = createDevice();
            var samples = new float[BLOCK * 2];
            var submitted = 0L;
            var started = false;
            var exhausted = false;
            while (true)
            {
                if (token.IsCancellationRequested)
                {
                    if (started)
                    {
                        output.Pause(true);
                        lock (clockGate)
                        {
                            ReadPosition(output, start);
                        }
                    }
                    return;
                }
                int queued;
                lock (clockGate)
                {
                    queued = ReadPosition(output, start);
                }
                if (token.IsCancellationRequested)
                {
                    continue;
                }
                if (submitted >= limit && queued == 0)
                {
                    if (bounded)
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
                        reader!(first + submitted, block);
                    }
                    else if (exhausted || first + submitted < 0)
                    {
                        if (!exhausted)
                        {
                            frames = (int)Math.Min(frames, -(first + submitted));
                        }
                        block.Clear();
                    }
                    else
                    {
                        var read = decoder.Read(block) / 2;
                        if (read == 0)
                        {
                            exhausted = true;
                            if (!bounded)
                            {
                                limit = submitted;
                            }
                            continue;
                        }
                        frames = read;
                    }
                    output.Write(block[..(frames * 2)]);
                    submitted += frames;
                    continue;
                }
                if (!started)
                {
                    // Set gain before playback, but keep clock reads independent of device startup.
                    lock (clockGate)
                    {
                        output.Gain = (float)volume;
                        gainOutput = output;
                    }
                    output.Pause(false);
                    started = true;
                    lock (clockGate)
                    {
                        activeOutput = output;
                        emptyTransitions = 0;
                        outputStart = start;
                    }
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
        finally
        {
            lock (clockGate)
            {
                gainOutput = null;
                activeOutput = null;
            }
            output?.Dispose();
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
