namespace NanoVideo.Core.Projects;

public sealed record AudioContent : ContentComponent
{
    public override ClipKind Kind => ClipKind.Audio;
}
