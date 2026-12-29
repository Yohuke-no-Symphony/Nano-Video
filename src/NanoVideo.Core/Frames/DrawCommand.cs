namespace NanoVideo.Core.Frames;

/// <summary>画布坐标下的绘图指令。颜色为非预乘 ARGB，线段以宽、高表示向量。</summary>
public sealed record DrawCommand(float X, float Y, float Width, float Height, uint Color)
{
    public Projects.MaterialInstance? Material { get; init; }
    public Guid? TextStyleId { get; init; }
    public ShapeKind Shape { get; init; }
    public string Content { get; init; } = "";
    public float StrokeWidth { get; init; }
    public float Rotation { get; init; }
    public float Radius { get; init; }
    public RadialGradient? Gradient { get; init; }
    public bool Additive { get; init; }
}
