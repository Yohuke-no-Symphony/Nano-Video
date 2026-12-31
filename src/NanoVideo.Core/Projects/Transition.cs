namespace NanoVideo.Core.Projects;

public sealed record Transition(Guid Id, Guid LeftId, Guid RightId, VideoTime Duration, EffectInstance Effect) : IComponentHost
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IEnumerable<ClipComponent> MountedComponents => [Effect];
}
