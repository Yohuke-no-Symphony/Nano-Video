namespace VisualMusic.Core.Projects;

public sealed record ClipTransform
{
    public double X { get; init; }
    public double Y { get; init; }
    public double ScaleX { get; init; } = 1;
    public double ScaleY { get; init; } = 1;
    public double Rotation { get; init; }
    public double AnchorX { get; init; } = .5;
    public double AnchorY { get; init; } = .5;
    public double Opacity { get; init; } = 1;
    public BlendMode BlendMode { get; init; }
}
