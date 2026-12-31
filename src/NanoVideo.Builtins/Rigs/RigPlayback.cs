namespace NanoVideo.Core.Projects;

public sealed class RigPlayback
{
    private readonly RigLayerMixer? mixer;
    private readonly FrameRate rate;

    /// <summary>Previews an in-memory action using the same curve validation as a stored motion.</summary>
    public RigPlayback(RigBinding binding, RigInstance instance, RigAnimation animation, FrameRate rate)
    {
        if (instance.Mapping is null || animation.RigId == Guid.Empty || !RigResources.ValidAnimation(animation))
        {
            throw RigBinding.Invalid(animation.Id);
        }
        this.rate = rate;
        Binding = binding;
        Animation = animation;
        _ = Evaluate(instance, 0);
    }

    public RigPlayback(ProjectDocument document, RigInstance instance, RigBinding? shared = null, FrameRate? animatorRate = null)
    {
        rate = animatorRate ?? document.FrameRate;
        if (instance.Mapping is null)
        {
            throw RigBinding.Invalid(instance.RigId);
        }
        Binding = shared ?? new RigBinding(RigResources.Get<RigAsset>(document, instance.RigId));
        Pose = instance.PoseId is { } pose ? RigResources.Get<RigPose>(document, pose) : null;
        if (instance.AnimationId is { } id)
        {
            var motion = document.Resources.FirstOrDefault(r => r.Id == id) ?? throw RigBinding.Invalid(id);
            if (RigResources.IsAnimator(motion))
            {
                mixer = new RigLayerMixer(document, RigResources.Read<RigAnimator>(motion), Binding, instance);
            }
            else
            {
                Animation = RigResources.Read<RigAnimation>(motion);
            }
        }
        _ = Evaluate(instance, 0);
    }

    public RigBinding Binding { get; }
    public RigPose? Pose { get; }
    public RigAnimation? Animation { get; }
    public RigAnimator? Animator => mixer?.Animator;
    public bool IsConditional => mixer?.Conditional == true;
    public Guid? MotionId => Animation?.Id ?? Animator?.Id;

    public bool CanReuse(RigInstance instance) => instance.RigId == Binding.Asset.Id && instance.PoseId == Pose?.Id &&
        instance.AnimationId == MotionId && instance.Mapping is not null && (mixer is null || mixer.Matches(instance));

    public RigPlaybackSession CreateSession(RigInstance instance,
        Func<double, CancellationToken, ValueTask<RigParameterInput>>? sample = null) =>
        new(this, mixer, instance, rate, sample);

    public RigFrame Evaluate(RigInstance instance, VideoTime sourceTime)
    {
        if (mixer is null)
        {
            return Binding.Evaluate(instance, sourceTime, Pose, Animation);
        }
        if (mixer.Conditional)
        {
            using var session = CreateSession(instance);
            return session.Evaluate(sourceTime);
        }
        mixer.Validate(instance);
        var clock = mixer.Clock(instance, sourceTime);
        var state = mixer.Step(instance, clock, null, RigParameterInput.Empty);
        return Binding.Evaluate(instance, sourceTime, Pose, null, new(mixer, state));
    }
}
