namespace NanoVideo.Core.Projects;

internal sealed class RigLayerTrack
{
    private readonly RigMotionSampler sampler;
    private readonly RigAnimationLayer layer;
    private readonly Dictionary<string, double>? mask;
    private readonly IReadOnlyDictionary<Guid, RigParameter> parameters;
    private readonly RigStateSample[] schedule;
    private readonly RigTransition[] order;

    internal RigLayerTrack(RigAnimationLayer layer, RigMotionSampler sampler, Dictionary<string, double>? mask,
        IReadOnlyDictionary<Guid, RigParameter> parameters)
    {
        this.sampler = sampler;
        this.layer = layer;
        this.mask = mask;
        this.parameters = parameters;
        order = layer.Transitions.Concat(RigResources.States(layer.States)
            .SelectMany(s => s.SubMachine?.Transitions ?? [])).ToArray();
        Initial = new(Descend([], layer.States.Single(s => s.Id == layer.InitialState), null), 0);
        if (layer.Mode == RigLayerMode.Conditional)
        {
            schedule = [];
            return;
        }
        var defaults = parameters.ToDictionary(p => p.Key, p => p.Value.DefaultValue);
        List<RigStateSample> entries = [Initial];
        foreach (var moment in order.Select(t => t.At).Distinct().Order())
        {
            var next = Step(entries[^1], moment, defaults);
            if (next != entries[^1])
            {
                entries.Add(next);
            }
        }
        schedule = [.. entries];
    }

    internal RigStateSample Initial { get; }
    internal bool Conditional => layer.Mode == RigLayerMode.Conditional;

    internal RigStateSample Timed(VideoTime clock)
    {
        var low = 0;
        var high = schedule.Length;
        while (low + 1 < high)
        {
            var middle = (low + high) / 2;
            if ((schedule[middle].StoppedAt ?? schedule[middle].Entry) <= clock)
            {
                low = middle;
            }
            else
            {
                high = middle;
            }
        }
        return schedule[low];
    }

    private static RigState[] Descend(RigState[] path, RigState state, Guid? destination)
    {
        List<RigState> result = [.. path, state];
        while (state.SubMachine is { } sub)
        {
            if (state.Id == destination)
            {
                destination = null;
            }
            state = destination is null ? sub.States.Single(s => s.Id == sub.InitialState) :
                sub.States.Single(s => s.Id == destination || s.SubMachine is { } child &&
                    RigResources.States(child.States).Any(c => c.Id == destination));
            result.Add(state);
        }
        return [.. result];
    }

    internal RigStateSample Step(RigStateSample current, VideoTime clock, Dictionary<Guid, double> inputs)
    {
        if (current.ExitDepth == 0 || layer.Muted)
        {
            return current;
        }
        var fade = current.Fade;
        var fading = fade is not null && clock < current.Entry + fade.Duration;
        var interrupt = fading && Conditional ? fade : null;
        if (interrupt is { Transition.Interruption: RigInterruption.None })
        {
            return current;
        }
        IEnumerable<RigStateSample> candidates = interrupt?.Transition.Interruption switch
        {
            RigInterruption.Source => [interrupt.From],
            RigInterruption.SourceThenDestination => [interrupt.From, current],
            RigInterruption.DestinationThenSource => [current, interrupt.From],
            _ => [current]
        };
        foreach (var origin in candidates)
        {
            if (Find(origin, interrupt, clock, inputs) is not { } match)
            {
                continue;
            }
            var (edge, depth) = match;
            var stopped = origin;
            while (true)
            {
                foreach (var condition in edge.Conditions)
                {
                    if (parameters[condition.ParameterId].Kind == RigParameterKind.Trigger)
                    {
                        inputs[condition.ParameterId] = 0;
                    }
                }
                if (edge.To != Guid.Empty)
                {
                    var graph = depth == 0 ? layer.States : origin.Path[depth - 1].SubMachine!.States;
                    var path = Descend(origin.Path[..depth], graph.Single(s => s.Id == edge.To), edge.DestinationStateId);
                    var seconds = edge.FadeDuration(sampler.Duration(origin.State, inputs), origin.State.Speed);
                    var snapshot = fading ? Pose(current, clock, inputs) : null;
                    return new(path, clock, edge.Offset, seconds > 0
                        ? new(edge, current with { Fade = null }, seconds, snapshot) : null);
                }
                stopped = stopped with
                {
                    ExitDepth = depth, StoppedAt = clock, Fade = null,
                    StoppedPose = stopped.StoppedPose ?? Pose(current, clock, inputs)
                };
                if (depth == 0 || Find(stopped, null, clock, inputs) is not { } parent)
                {
                    return stopped;
                }
                (edge, depth) = parent;
            }
        }
        return current;
    }

    private (RigTransition Edge, int Depth)? Find(RigStateSample sample, RigFade? interrupt, VideoTime clock,
        IReadOnlyDictionary<Guid, double> inputs)
    {
        var last = sample.ExitDepth < 0 ? sample.Path.Length : sample.ExitDepth;
        // Parent Any State can interrupt a child. Local state edges take precedence over general parent exits.
        for (var pass = 0; pass < 2; pass++)
        {
            for (var index = 0; index < last; index++)
            {
                var depth = pass == 0 ? index : last - index - 1;
                var active = sample.Path[depth];
                var edges = depth == 0 ? layer.Transitions : sample.Path[depth - 1].SubMachine!.Transitions;
                var candidates = Conditional ? edges.AsSpan() : AtTime(edges, clock);
                foreach (var edge in candidates)
                {
                    if (edge.From != (pass == 0 ? Guid.Empty : active.Id) ||
                        edge.SourceStateId is { } source && !sample.Path.Any(p => p.Id == source))
                    {
                        continue;
                    }
                    if (!Conditional)
                    {
                        return (edge, depth);
                    }
                    if (active.SubMachine is not null && pass == 1 && edge.SourceStateId is null &&
                        sample.ExitDepth != depth + 1 && edge.Conditions.Length == 0 && edge.ExitTime is null)
                    {
                        continue;
                    }
                    if (edge.To == active.Id && !edge.CanTransitionToSelf && sample.ExitDepth < 0 &&
                        (edge.DestinationStateId is null || sample.Path.Any(p => p.Id == edge.DestinationStateId)))
                    {
                        continue;
                    }
                    if (interrupt is not null && (edge == interrupt.Transition || interrupt.Transition.OrderedInterruption &&
                        Array.IndexOf(order, edge) >= Array.IndexOf(order, interrupt.Transition)))
                    {
                        continue;
                    }
                    if (edge.ExitTime is { } threshold &&
                        sample.Elapsed(clock) < threshold * sampler.Duration(sample.State, inputs))
                    {
                        continue;
                    }
                    if (edge.Conditions.All(c => Match(c, inputs[c.ParameterId])))
                    {
                        return (edge, depth);
                    }
                }
            }
        }
        return null;
    }

    private static ReadOnlySpan<RigTransition> AtTime(RigTransition[] edges, VideoTime clock)
    {
        // RigValidation requires strictly increasing times within each timed state machine.
        var low = 0;
        var high = edges.Length;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            var at = edges[middle].At;
            if (at == clock)
            {
                return edges.AsSpan(middle, 1);
            }
            if (at < clock)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        return [];
    }

    private static bool Match(RigCondition condition, double value) => condition.Comparison switch
    {
        RigComparison.Greater => value > condition.Value,
        RigComparison.Less => value < condition.Value,
        RigComparison.Equal => value == condition.Value,
        RigComparison.NotEqual => value != condition.Value,
        RigComparison.True => value != 0,
        RigComparison.False => value == 0,
        _ => false
    };

    private RigPoseMix Pose(RigStateSample sample, VideoTime clock, IReadOnlyDictionary<Guid, double> inputs)
    {
        if (sample.StoppedPose is { } stopped)
        {
            return stopped;
        }
        var target = sampler.Sample(sample, clock, inputs);
        if (sample.Fade is not { } fade || clock >= sample.Entry + fade.Duration)
        {
            return target;
        }
        var amount = fade.Weight(clock - sample.Entry);
        var pose = new RigPoseMix();
        pose.Append(fade.Interrupted ?? sampler.Sample(fade.From, clock, inputs), 1 - amount);
        pose.Append(target, amount);
        return pose;
    }

    internal RigLayerStatus Apply(RigStateSample sample, VideoTime clock, IReadOnlyDictionary<Guid, double> inputs,
        Dictionary<string, PropertyValue> values, Dictionary<string, PropertyValue> defaults)
    {
        var pose = Pose(sample, clock, inputs);
        if (!layer.Muted && layer.Weight > 0)
        {
            foreach (var (key, channel) in pose.Channels)
            {
                var weight = layer.Weight * channel.Weight * (mask?.GetValueOrDefault(key) ?? 1);
                if (weight <= 0)
                {
                    continue;
                }
                var start = values[key];
                var target = channel.Value;
                if (layer.Additive && !key.EndsWith(".Image", StringComparison.Ordinal))
                {
                    var basis = defaults[key];
                    target = target.Count == 2 ? new PropertyValue(start.Vector + (target.Vector - basis.Vector)) :
                        new PropertyValue(start.Scalar + (target.Scalar - basis.Scalar));
                }
                var result = RigPoseMix.Mix(key, start, target, layer.Additive ? weight : Math.Min(1, weight));
                if (!result.IsValid)
                {
                    throw RigBinding.Invalid(key);
                }
                values[key] = result;
            }
        }
        var fade = sample.Fade is { } active && clock < sample.Entry + active.Duration ? active : null;
        var duration = sampler.Duration(sample.State, inputs);
        return new(layer.Id, sample.Path.Select(p => p.Id).ToArray(), duration > 0 ? sample.Elapsed(clock) / duration : 0)
        {
            Exited = sample.ExitDepth >= 0,
            FromPath = fade?.From.Path.Select(p => p.Id).ToArray() ?? [],
            TransitionId = fade?.Transition.Id,
            TransitionWeight = fade?.Weight(clock - sample.Entry) ?? 1,
            MotionWeights = pose.Motions.AsReadOnly()
        };
    }
}
