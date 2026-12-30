namespace NanoVideo.Core.Frames;

/// <summary>A drawing command in canvas coordinates. Colors use straight ARGB and line vectors use width and height.</summary>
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
