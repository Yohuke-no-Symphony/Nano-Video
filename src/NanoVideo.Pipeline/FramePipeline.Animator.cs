using System.Runtime.CompilerServices;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    private FrameRate animatorRate = null!;
    private readonly AsyncLocal<Dictionary<Guid, RigFrame>?> evaluatedRigs = new();
    private readonly AsyncLocal<object?> animatorRevision = new();
    private readonly AsyncLocal<Func<double, CancellationToken, ValueTask<FramePreview?>>?> animatorPreview = new();
    private readonly ConditionalWeakTable<object, Dictionary<(string? Path, Guid Clip), RigPlaybackSession>> animatorSessions = new();

    // A preview revision owns the whole tree, including public inputs animated by the parent.
    private object AnimatorRevision => animatorRevision.Value ?? (object?)evaluating.Value ?? this;

    private void ValidateAnimatorOutputs()
    {
        var sequence = file.Document.Sequence;
        foreach (var clip in sequence.Tracks.SelectMany(t => t.Clips).Where(c => !c.ContentDisabled && c.Rig is not null))
        {
            foreach (var binding in clip.Rig!.Parameters.Where(p => p.Source == RigParameterSource.Component))
            {
                var source = ProjectReferences.Components(sequence).FirstOrDefault(c => c.Id == binding.SourceId);
                if (source is null || source.Enabled && (componentSchemas?.GetValueOrDefault(source.ScriptId) is not { } schema ||
                    !schema.Outputs.Any(port => port.Id == binding.Output && port.Type == "Number")))
                {
                    throw RigBinding.Invalid($"{clip.Name} · {binding.SourceId} · {binding.Output}");
                }
            }
        }
    }

    internal RigFrame? RigFrameAt(Guid clipId, double seconds, params Guid[] instanceIds)
    {
        var frame = completed;
        if (frame is not null && Math.Abs(frame.Seconds - seconds) > 1e-8)
        {
            frame = recordedInstances.Find(seconds);
        }
        if (lifetime.IsClosing || frame is null || !ReferenceEquals(preview, frame.Preview) ||
            Math.Abs(frame.Seconds - seconds) > 1e-8)
        {
            return null;
        }
        foreach (var id in instanceIds)
        {
            frame = frame?.Children?.GetValueOrDefault(id);
        }
        return frame?.Rigs?.GetValueOrDefault(clipId);
    }

    private ValueTask<RigFrame> EvaluateRigAsync(RigPlayback playback, ClipSample clip, RigInstance instance,
        CancellationToken token)
    {
        var layer = clip.Clip;
        var parameters = playback.Animator?.Parameters.Length > 0;
        var components = parameters && (instance.Parameters.Any(p => p.Source == RigParameterSource.Component) ||
            componentWorker is not null && (layer.Components.Any(c => c.Enabled) ||
                ProjectReferences.Components((evaluating.Value?.Engine ?? engine).Sequence)
                    .Any(c => c.Enabled && c.Objects.Values.Contains(layer.Id))));
        var board = parameters && instance.Parameters.Any(p => p.Source == RigParameterSource.Blackboard);
        var external = components || board;
        if (!playback.IsConditional && !external)
        {
            return ValueTask.FromResult(playback.Evaluate(instance, clip.SourceSeconds));
        }
        var range = file.Document.Range;
        var offset = range.RestartAnimation && range.Start > layer.Start ? layer.SourceTime(range.Start) : 0;
        var sessions = animatorSessions.GetOrCreateValue(AnimatorRevision);
        var key = (instancePath.Value, layer.Id);
        RigPlaybackSession? session;
        lock (sessions)
        {
            if (!sessions.TryGetValue(key, out session))
            {
                var localOnly = components && HasOnlyLocalAnimatorInputs(layer, (evaluating.Value?.Engine ?? engine).Sequence);
                session = playback.CreateSession(layer.Rig!, external
                    ? (source, ct) => SampleAnimator(layer, components, board, localOnly, source + offset, ct) : null);
                sessions.Add(key, session);
            }
        }
        return session.EvaluateAsync(clip.SourceSeconds - offset, token, instance);
    }

    private static bool HasOnlyLocalAnimatorInputs(Clip layer, TimelineSequence sequence)
    {
        var local = layer.Components.Select(c => c.Id).ToHashSet();
        // A script can write on its own clip or through a bound object. Check both output and command routes.
        return !layer.Components.Any(c => c.EffectStart < 0) &&
            !layer.Rig!.Parameters.Any(p => p.Source == RigParameterSource.Component && !local.Contains(p.SourceId)) &&
            !ProjectReferences.Components(sequence).Any(c => !local.Contains(c.Id) && c.Objects.Values.Contains(layer.Id));
    }

    private async ValueTask<RigParameterInput> SampleAnimator(Clip layer, bool components, bool hasBoard,
        bool localOnly, double source, CancellationToken token)
    {
        // Compute the untrimmed origin first so a split does not shift an exact tick backwards by rounding.
        var time = layer.Start - layer.SourceIn / layer.Speed + source / layer.Speed;
        // Keep the complete controller clock and trimmed prefix. Prior to that prefix every local output
        // is inactive, so the normal fallback values apply without evaluating the rest of the timeline.
        if (localOnly && time - layer.Start < -layer.LocalOffset)
        {
            if (!hasBoard)
            {
                return RigParameterInput.Empty;
            }
            components = false;
        }
        var snapshot = animatorPreview.Value is { } resolve ? await resolve(time, token).ConfigureAwait(false) : evaluating.Value;
        var board = (snapshot?.Engine ?? engine).Blackboard;
        ComponentFrame? result = null;
        if (components)
        {
            await SampleAnimatorProperties(snapshot, time, token, frame => result = frame, layer).ConfigureAwait(false);
        }
        Dictionary<Guid, double> values = [];
        foreach (var binding in layer.Rig!.Parameters)
        {
            if (binding.Source == RigParameterSource.Blackboard)
            {
                var entry = board.Entries.FirstOrDefault(e => e.Id == binding.SourceId);
                if (entry is not { Kind: BlackboardKind.Boolean or BlackboardKind.Enum or BlackboardKind.Number,
                    Value.Value: { Count: 1 } number })
                {
                    throw RigBinding.Invalid(binding.SourceId);
                }
                values[binding.ParameterId] = number.X;
            }
            else if (components && binding.Source == RigParameterSource.Component && result?.Inactive.Contains(binding.SourceId) != true)
            {
                if (result?.Read(binding.SourceId, binding.Output) is not { Count: 1 } number)
                {
                    throw RigBinding.Invalid($"{binding.SourceId} · {binding.Output}");
                }
                values[binding.ParameterId] = number.X;
            }
        }
        return new(values, result is null ? [] : [.. result.AnimatorWrites.Where(w => w.TargetId == layer.Id)]);
    }

    private async ValueTask<FramePreview?> SampleChildPreview(FramePipeline child, FramePreview? childPreview,
        Clip clip, double childTime, CancellationToken token)
    {
        var local = (childTime - child.file.Document.Range.Start - clip.SourceIn) / clip.Speed;
        var time = clip.Start + local;
        var parent = animatorPreview.Value is { } resolve ? await resolve(time, token).ConfigureAwait(false) : evaluating.Value;
        var properties = await SampleAnimatorProperties(parent, time, token).ConfigureAwait(false);
        if (parent is not null)
        {
            clip = parent.Engine.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == clip.Id);
        }
        return ResolveChildPreview(child, childPreview, clip, local, properties);
    }

    private async ValueTask<PropertyFrame?> SampleAnimatorProperties(FramePreview? snapshot, double time,
        CancellationToken token, Action<ComponentFrame>? capture = null, Clip? target = null)
    {
        var inputs = snapshot is null ? propertySet : snapshot.Properties;
        if (inputs is null)
        {
            return null;
        }
        var previous = evaluating.Value;
        evaluating.Value = snapshot;
        try
        {
            var context = ScriptFrame(time, animatorRate);
            if ((target is null || time >= target.Start) && file.Document.Range.Start == 0 &&
                inputs.EvaluationAt(time) is { Error: null } ready && ready.Rate == animatorRate && ready.FrameIndex == context.FrameIndex)
            {
                capture?.Invoke(ready);
                return inputs.Read(ready, context, token);
            }
            return await EvaluatePropertiesAsync(inputs, context, token, publish: false, capture: capture,
                replayTarget: target).ConfigureAwait(false);
        }
        finally
        {
            evaluating.Value = previous;
        }
    }

    private void DisposeAnimatorHistory()
    {
        foreach (var sessions in animatorSessions)
        {
            foreach (var session in sessions.Value.Values)
            {
                session.Dispose();
            }
        }
        animatorSessions.Clear();
    }
}
