namespace NanoVideo.Core.Projects;

public sealed record ImageContent : ContentComponent
{
    public override ClipKind Kind => ClipKind.Image;
}
