namespace NanoVideo.Core.Projects;

public sealed record MovieContent : ContentComponent
{
    public override ClipKind Kind => ClipKind.Video;
}
