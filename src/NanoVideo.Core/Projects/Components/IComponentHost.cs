namespace NanoVideo.Core.Projects;

public interface IComponentHost
{
    Guid Id { get; }
    IEnumerable<ClipComponent> MountedComponents { get; }
}
