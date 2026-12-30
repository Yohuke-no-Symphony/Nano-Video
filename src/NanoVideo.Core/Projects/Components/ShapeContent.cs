namespace NanoVideo.Core.Projects;

public sealed record ShapeContent : ContentComponent
{
    public override ClipKind Kind => ClipKind.Shape;
    public ShapeLayer? Shape { get; init; }
}
