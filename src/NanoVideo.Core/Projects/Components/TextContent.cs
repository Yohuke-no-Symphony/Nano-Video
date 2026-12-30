namespace NanoVideo.Core.Projects;

public sealed record TextContent : ContentComponent
{
    public override ClipKind Kind => ClipKind.Text;
    public TextLayer? Text { get; init; }
}
