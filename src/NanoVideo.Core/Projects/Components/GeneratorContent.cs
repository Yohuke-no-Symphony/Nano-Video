namespace NanoVideo.Core.Projects;

public sealed record GeneratorContent : ContentComponent
{
    public override ClipKind Kind => ClipKind.Effect;
    public EffectInstance? Generator { get; init; }
}
