using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private ComponentSimulation ScriptSimulation(ComponentSchema schema, ScriptComponent component, Guid owner,
        Clip? clip, FramePropertySet inputs, FrameRate rate)
    {
        var start = (clip?.Start ?? 0) + component.EffectStart;
        var offset = clip?.LocalOffset ?? 0;
        var range = file.Document.Range;
        VideoTime origin = range.RestartAnimation ? Math.Max(start - offset, range.Start) : start - offset;
        return new(inputs.SimulationVersion, origin, Sample);

        (FrameContext, ComponentInputs) Sample(double source)
        {
            var local = source - start;
            var context = ScriptFrame(source, rate) with
            {
                ClipSeconds = local + offset,
                ClipSourceSeconds = clip?.SourceTime(source) ?? source,
                Text = TextTimingSnapshot.At(clip, source - (clip?.Start ?? 0))
            };
            return (context, ResolveInputs(schema, component, owner, source, local, inputs));
        }
    }

    private FrameContext ScriptFrame(VideoTime source, FrameRate? sampleRate = null)
    {
        var range = file.Document.Range;
        // Ordinary selections preserve timeline history. Reset the simulation clock only when restarting animation.
        var elapsed = range.RestartAnimation ? source - range.Start : source;
        var length = range.RestartAnimation ? Duration : SourceDuration;
        var rate = sampleRate ?? file.Document.FrameRate;
        var index = checked((long)Math.Floor(Math.BitIncrement(elapsed * rate.Numerator / rate.Denominator)));
        var context = new FrameContext(index, rate)
        {
            AnimationSeconds = elapsed,
            LocalSeconds = elapsed,
            MediaSeconds = source,
            TimelineProgress = length > 0 ? Math.Clamp(elapsed / length, 0, 1) : 0,
            SourceProgress = SourceDuration > 0 ? Math.Clamp(source / SourceDuration, 0, 1) : 0
        };
        return Describe(context, evaluating.Value?.Engine ?? engine);
    }

    // Prepare script inputs before entering synchronous particle simulation callbacks. Keep historical samples out of the inspector.
    private async ValueTask<Func<double, PropertyFrame?>?> SampleComponentHistoryAsync(double origin, double target,
        int stepsPerSecond, CancellationToken token, CancellationToken simulationToken, long firstSampleTick)
    {
        if (componentWorker is null)
        {
            return null;
        }
        var inputs = evaluating.Value?.Properties ?? propertySet;
        if (inputs is null)
        {
            return null;
        }
        var final = origin + target;
        var request = renderRequest.Value;
        var lastTick = checked((long)Math.Floor(Math.BitIncrement(target * stepsPerSecond)));
        var history = new Dictionary<long, PropertyFrame>();
        for (var tick = firstSampleTick; tick <= lastTick; tick++)
        {
            history.Add(tick, await Sample(origin + tick / (double)stepsPerSecond,
                tick == 0 ? 0 : 1d / stepsPerSecond).ConfigureAwait(false));
        }
        var last = Math.Abs(lastTick / (double)stepsPerSecond - target) < 1e-10 &&
            history.TryGetValue(lastTick, out var exact) ? exact :
            await Sample(final, Math.Max(0, target - lastTick / (double)stepsPerSecond)).ConfigureAwait(false);
        return seconds => Math.Abs(seconds - final) < 1e-10 ? last :
            history.GetValueOrDefault((long)Math.Round((seconds - origin) * stepsPerSecond));

        ValueTask<PropertyFrame> Sample(double source, double window)
        {
            // Supersession stops between complete script samples. Only the lifetime token may interrupt the worker.
            simulationToken.ThrowIfCancellationRequested();
            if (request is not null)
            {
                request.ParticleInputSamples++;
            }
            if ((previewRecording.Value?.WarmupComponents ?? inputs.Latest) is { } current &&
                Math.Abs(source - current.Time) < 1e-10)
            {
                if (request is not null)
                {
                    request.ParticleInputReuses++;
                }
                return ValueTask.FromResult(inputs.Read(current, ScriptFrame(source), token, window));
            }
            return EvaluatePropertiesAsync(inputs, ScriptFrame(source), token, publish: false, eventWindow: window);
        }
    }
}
