namespace NanoVideo.Core.Projects;

public sealed record RigSlot(Guid Id, string Name, Guid ImageId, RigMesh Mesh)
{
    public Guid[] Alternatives { get; init; } = [];
    public bool Hidden { get; init; }
}
