namespace NanoVideo.Core.Projects;

public sealed record CompositionContent : ContentComponent
{
    public override ClipKind Kind => ClipKind.Composition;
    public Guid? CompositionId { get; init; }
}
