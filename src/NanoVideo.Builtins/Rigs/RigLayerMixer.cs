namespace NanoVideo.Core.Projects;

internal sealed class RigLayerMixer
{
    private readonly RigLayerTrack[] tracks;
    private readonly Dictionary<Guid, Guid>? mapping;

    public RigLayerMixer(ProjectDocument document, RigAnimator animator, RigBinding binding, RigInstance instance)
    {
        Animator = animator;
        mapping = animator.RigId == binding.Asset.Id ? null : new(instance.Mapping);
        var defaults = RigChannels.Defaults(binding.Asset);
        Dictionary<Guid, RigAnimation> motions = [];
        foreach (var id in animator.Layers.SelectMany(layer => layer.States).Select(state => state.AnimationId).Distinct())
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
        tracks = animator.Layers.Select(layer => new RigLayerTrack(layer, motions)).ToArray();
    }

    public RigAnimator Animator { get; }

    public bool Matches(RigInstance instance) => mapping is null || mapping.Count == instance.Mapping.Count &&
        mapping.All(entry => instance.Mapping.TryGetValue(entry.Key, out var id) && id == entry.Value);

    public void Apply(RigInstance instance, double sourceTime, Dictionary<string, PropertyValue> values,
        Dictionary<string, PropertyValue> defaults)
    {
        if (!Matches(instance))
        {
            throw RigBinding.Invalid(instance.RigId);
        }
        var time = instance.Loop ? sourceTime % Animator.Duration : Math.Clamp(sourceTime, 0, Animator.Duration);
        if (time < 0)
        {
            time += Animator.Duration;
        }
        foreach (var track in tracks)
        {
            track.Apply(time, values, defaults);
        }
    }
}
