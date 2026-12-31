namespace NanoVideo.Core.Projects;

public sealed class RigPlayback
{
    private readonly RigLayerMixer? mixer;

    public RigPlayback(ProjectDocument document, RigInstance instance, RigBinding? shared = null)
    {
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
    public Guid? MotionId => Animation?.Id ?? Animator?.Id;

    public bool CanReuse(RigInstance instance) => instance.RigId == Binding.Asset.Id && instance.PoseId == Pose?.Id &&
        instance.AnimationId == MotionId && instance.Mapping is not null && (mixer is null || mixer.Matches(instance));

    public RigFrame Evaluate(RigInstance instance, double sourceTime) =>
        Binding.Evaluate(instance, sourceTime, Pose, Animation, mixer);
}
