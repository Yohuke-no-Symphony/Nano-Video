namespace NanoVideo.Core.Projects;

/// <summary>以图层中心为基准的局部透明蒙版。</summary>
public sealed record LayerMask
{
    public VectorKind Kind { get; init; }
    public double Width { get; init; } = 320;
    public double Height { get; init; } = 180;
    public double OffsetX { get; init; }
    public double OffsetY { get; init; }
    public double Feather { get; init; }
    public bool Inverted { get; init; }
    public BezierPoint[] Points { get; init; } = [];
}
