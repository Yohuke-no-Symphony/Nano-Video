namespace NanoVideo.Core.Projects;

public sealed record RigAnimator(Guid Id, Guid RigId, double Duration, RigAnimationLayer[] Layers)
{
    public const string TYPE_ID = "NanoVideo.RigAnimator";
}
