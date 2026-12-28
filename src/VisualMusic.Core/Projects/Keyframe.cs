namespace VisualMusic.Core.Projects;

public sealed record Keyframe(double Time, double Value)
{
    public InterpolationKind Interpolation { get; init; }
    public double InTangent { get; init; }
    public double OutTangent { get; init; }
}
