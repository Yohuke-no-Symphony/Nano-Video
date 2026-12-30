namespace NanoVideo.Core.Projects;

public sealed record AdjustmentContent : ContentComponent
{
    public override ClipKind Kind => ClipKind.Adjustment;
}
