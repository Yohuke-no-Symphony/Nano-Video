namespace NanoVideo.Core.Projects;

internal sealed class RigLayerMixer
{
    private readonly RigLayerTrack[] tracks;
    private readonly Dictionary<Guid, RigParameter> parameters;
    private readonly Dictionary<string, RigParameter> names;

    internal bool Conditional => tracks.Any(track => track.Conditional);
    private readonly Dictionary<Guid, Guid>? mapping;

    public RigLayerMixer(ProjectDocument document, RigAnimator animator, RigBinding binding, RigInstance instance)
    {
        Animator = animator;
        parameters = animator.Parameters.ToDictionary(p => p.Id);
        names = animator.Parameters.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        mapping = animator.RigId == binding.Asset.Id ? null : new(instance.Mapping);
        var defaults = RigChannels.Defaults(binding.Asset);
        Dictionary<Guid, RigAnimation> motions = [];
        foreach (var id in RigResources.Motions(animator))
        {
            var motion = RigResources.Get<RigAnimation>(document, id);
            if (motion.RigId != animator.RigId)
            {
                throw RigBinding.Invalid(id);
            }
            var curves = mapping is null ? motion.Curves : motion.Curves
                .Select(curve => curve with { Property = RigChannels.Map(curve.Property, mapping) }).ToArray();
            HashSet<string> keys = [];
            foreach (var curve in curves)
            {
                if (!defaults.TryGetValue(curve.Property, out var value) || value.Count != curve.Channels ||
                    !keys.Add(curve.Property))
                {
                    throw RigBinding.Invalid(curve.Property);
                }
            }
            motions.Add(id, motion with { Curves = curves });
        }
        var sampler = new RigMotionSampler(motions);
        tracks = animator.Layers.Select(layer =>
        {
            var mask = layer.MaskId is { } id ? RigResources.Get<RigMask>(document, id) : null;
            if (mask is not null && mask.RigId != animator.RigId)
            {
                throw RigBinding.Invalid(mask.Id);
            }
            return new RigLayerTrack(layer, sampler, RigMaskWeights.Resolve(mask, binding.Asset, mapping), parameters);
        }).ToArray();
    }

    public RigAnimator Animator { get; }

    public bool Matches(RigInstance instance) => mapping is null || mapping.Count == instance.Mapping.Count &&
        mapping.All(entry => instance.Mapping.TryGetValue(entry.Key, out var id) && id == entry.Value);

    internal VideoTime Origin(RigInstance instance, VideoTime sourceTime) => instance.Loop
        ? Math.Floor(Math.BitIncrement(sourceTime / Animator.Duration)) * Animator.Duration : 0;

    internal VideoTime Clock(RigInstance instance, VideoTime sourceTime)
    {
        var time = sourceTime - Origin(instance, sourceTime);
        return Math.Clamp(time, 0, Animator.Duration);
    }

    internal void Validate(RigInstance instance)
    {
        HashSet<Guid> bound = [];
        if (!Matches(instance) || instance.Parameters is null)
        {
            throw RigBinding.Invalid(instance.RigId);
        }
        foreach (var input in instance.Parameters)
        {
            if (input is null || !parameters.TryGetValue(input.ParameterId, out var p) || !bound.Add(p.Id) ||
                !Enum.IsDefined(input.Source) || !p.Accepts(input.Value) ||
                input.Source is RigParameterSource.Blackboard or RigParameterSource.Component && input.SourceId == Guid.Empty ||
                input.Source == RigParameterSource.Component && string.IsNullOrWhiteSpace(input.Output))
            {
                throw RigBinding.Invalid(input?.ParameterId ?? instance.RigId);
            }
            if (input.Source == RigParameterSource.Curve)
            {
                var time = double.NegativeInfinity;
                foreach (var key in input.Keys ?? throw RigBinding.Invalid(p.Name))
                {
                    if (key is null || !key.IsValid || key.Time <= time || key.Channels != 1 || !p.Accepts(key.Value))
                    {
                        throw RigBinding.Invalid(p.Name);
                    }
                    time = key.Time;
                }
            }
        }
    }

    internal RigCheckpoint Step(RigInstance instance, VideoTime time, RigCheckpoint? previous, RigParameterInput inputs)
    {
        var values = parameters.ToDictionary(p => p.Key, p => p.Value.DefaultValue);
        foreach (var binding in instance.Parameters)
        {
            var p = parameters[binding.ParameterId];
            var value = binding.Value;
            if (binding.Source == RigParameterSource.Curve && binding.Keys.Length > 0 && binding.Keys[0].Time <= time)
            {
                value = p.Kind == RigParameterKind.Float ? new AnimationCurve("", binding.Keys).Evaluate(time) :
                    binding.Keys.Last(k => k.Time <= time).Value;
            }
            values[p.Id] = value;
        }
        foreach (var (id, input) in inputs.Values)
        {
            if (!parameters.TryGetValue(id, out var p) || !p.Accepts(input))
            {
                throw RigBinding.Invalid(id);
            }
            values[id] = input;
        }
        HashSet<Guid> high = [];
        foreach (var parameter in Animator.Parameters.Where(p => p.Kind == RigParameterKind.Trigger))
        {
            var id = parameter.Id;
            var isHigh = values[id] != 0;
            if (isHigh)
            {
                high.Add(id);
            }
            // A held trigger input produces exactly one event. A pending event survives until taken or reset.
            values[id] = isHigh && previous?.High.Contains(id) != true ? 1 : previous?.Parameters[id] ?? 0;
        }
        var scripts = previous is null ? new Dictionary<Guid, double>() : new(previous.Scripts);
        foreach (var write in inputs.Writes)
        {
            var p = write.ParameterId != Guid.Empty ? parameters.GetValueOrDefault(write.ParameterId) :
                names.GetValueOrDefault(write.Name ?? "");
            if (p is null || p.Kind != write.Kind || !p.Accepts(write.Value))
            {
                throw RigBinding.Invalid(write.Name ?? write.ParameterId.ToString());
            }
            if (p.Kind == RigParameterKind.Trigger)
            {
                values[p.Id] = write.Value;
            }
            else
            {
                scripts[p.Id] = write.Value;
            }
        }
        foreach (var pair in scripts)
        {
            values[pair.Key] = pair.Value;
        }
        var samples = new RigStateSample[tracks.Length];
        for (var i = 0; i < tracks.Length; i++)
        {
            var track = tracks[i];
            samples[i] = track.Conditional
                ? track.Step(previous?.Samples[i] ?? track.Initial, time, values)
                : track.Timed(time);
        }
        return new(samples, values, scripts, high);
    }

    internal RigLayerStatus[] Apply(RigInstance instance, VideoTime sourceTime, RigCheckpoint state,
        Dictionary<string, PropertyValue> values, Dictionary<string, PropertyValue> defaults)
    {
        var time = Clock(instance, sourceTime);
        var statuses = new RigLayerStatus[tracks.Length];
        for (var i = 0; i < tracks.Length; i++)
        {
            var track = tracks[i];
            var sample = track.Conditional ? state.Samples[i] : track.Timed(time);
            statuses[i] = track.Apply(sample, time, state.Parameters, values, defaults);
        }
        return statuses;
    }
}
