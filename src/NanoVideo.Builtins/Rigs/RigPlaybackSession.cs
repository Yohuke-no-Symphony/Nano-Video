using NanoVideo.Core.Frames;

namespace NanoVideo.Core.Projects;

/// <summary>Seekable pose history for a single clip and one immutable revision of its inputs.</summary>
public sealed class RigPlaybackSession : IDisposable
{
    private readonly RigPlayback playback;
    private readonly RigLayerMixer? mixer;
    private readonly RigInstance instance;
    private readonly FrameRate rate;
    private readonly ComponentHistory<double, RigCheckpoint> history = new(8L << 20);
    private readonly SemaphoreSlim gate = new(1);
    private readonly Func<double, CancellationToken, ValueTask<RigParameterInput>>? sample;
    private (VideoTime Origin, long Tick, RigCheckpoint State)? latest;

    internal RigPlaybackSession(RigPlayback playback, RigLayerMixer? mixer, RigInstance instance, FrameRate rate,
        Func<double, CancellationToken, ValueTask<RigParameterInput>>? sample)
    {
        this.playback = playback;
        this.mixer = mixer;
        this.instance = instance;
        this.rate = rate;
        this.sample = sample;
        mixer?.Validate(instance);
    }

    public RigFrame Evaluate(VideoTime sourceTime)
    {
        if (sample is not null)
        {
            throw new InvalidOperationException(nameof(EvaluateAsync));
        }
        return EvaluateAsync(sourceTime).GetAwaiter().GetResult();
    }

    public async ValueTask<RigFrame> EvaluateAsync(VideoTime sourceTime, CancellationToken token = default,
        RigInstance? evaluated = null)
    {
        token.ThrowIfCancellationRequested();
        if (mixer is null || !mixer.Conditional && sample is null)
        {
            return playback.Evaluate(evaluated ?? instance, sourceTime);
        }
        if (!double.IsFinite(sourceTime))
        {
            throw RigBinding.Invalid(sourceTime);
        }
        var clock = mixer.Clock(instance, sourceTime);
        var origin = mixer.Origin(instance, sourceTime);
        var position = clock * rate.Numerator / rate.Denominator;
        // Subtracting a large loop origin can lose more than one ulp of local time. Compare in source coordinates.
        var nearest = Math.Round(position);
        var aligned = origin + nearest * rate.Denominator / rate.Numerator;
        var target = checked((long)(instance.Loop && Math.BitDecrement(aligned) <= sourceTime
            ? nearest : Math.Floor(Math.BitIncrement(position))));
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var saved = history.Find(origin, target);
            if (latest is { } last && last.Origin == origin && last.Tick <= target && last.Tick > (saved?.Tick ?? -1))
            {
                saved = (last.Tick, last.State);
            }
            var state = saved?.State;
            var interval = Math.Max(1, rate.Numerator / rate.Denominator);
            for (var tick = (saved?.Tick ?? -1) + 1; tick <= target; tick++)
            {
                token.ThrowIfCancellationRequested();
                var time = tick * (double)rate.Denominator / rate.Numerator;
                var values = sample is null ? RigParameterInput.Empty :
                    await sample(origin + time, token).ConfigureAwait(false);
                state = mixer.Step(instance, time, state, values);
                if (tick % interval == 0)
                {
                    history.Remember(origin, tick, state, 256L + state.Samples.Length * 128L + state.Parameters.Count * 128L);
                }
            }
            latest = (origin, target, state!);
            return playback.Binding.Evaluate(evaluated ?? instance, sourceTime, playback.Pose, null, new(mixer, state!));
        }
        finally
        {
            gate.Release();
        }
    }

    public void Dispose()
    {
        history.Dispose();
        gate.Dispose();
    }
}
