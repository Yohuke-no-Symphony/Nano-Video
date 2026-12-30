namespace NanoVideo.Core.Projects;

/// <summary>Shape geometry in layer coordinates with stroke, fill and glow settings.</summary>
public sealed record ShapeLayer
{
    public VectorKind Kind { get; init; }
    public BezierPoint[] Points { get; init; } = [];
    public bool Closed { get; init; }
    public uint Fill { get; init; } = 0xFFFFFFFF;
    public uint? GradientEnd { get; init; }
    public bool Radial { get; init; }
    public uint Stroke { get; init; } = 0xFFFFFFFF;
    public double StrokeWidth { get; init; }
    public double StrokeEnd { get; init; } = 1;
    public double Radius { get; init; }
    public double Glow { get; init; }
}
