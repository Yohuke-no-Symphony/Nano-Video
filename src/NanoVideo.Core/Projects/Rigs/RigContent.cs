namespace NanoVideo.Core.Projects;

public sealed record RigContent : ContentComponent
{
    public override ClipKind Kind => ClipKind.Rig;
    public RigInstance? Instance { get; init; }
}
