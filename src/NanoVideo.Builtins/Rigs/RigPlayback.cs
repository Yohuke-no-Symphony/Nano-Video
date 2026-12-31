namespace NanoVideo.Core.Projects;

public sealed class RigPlayback
{
    public RigPlayback(ProjectDocument document, RigInstance instance, RigBinding? shared = null)
    {
        Binding = shared ?? new RigBinding(RigResources.Get<RigAsset>(document, instance.RigId));
        Pose = instance.PoseId is { } pose ? RigResources.Get<RigPose>(document, pose) : null;
        Animation = instance.AnimationId is { } animation ? RigResources.Get<RigAnimation>(document, animation) : null;
        _ = Evaluate(instance, 0);
    }

    public RigBinding Binding { get; }
    public RigPose? Pose { get; }
    public RigAnimation? Animation { get; }

    public RigFrame Evaluate(RigInstance instance, double sourceTime) =>
        Binding.Evaluate(instance, sourceTime, Pose, Animation);
}
