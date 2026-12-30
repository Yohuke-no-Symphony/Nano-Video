using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>A local alpha mask relative to the layer center.</summary>
[NanoVideo.Core.Scripting.DisallowMultipleComponent]
public sealed record LayerMask : ClipComponent
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Disabled { get; init; }
    public VectorKind Kind { get; init; }
    public double Width { get; init; } = 320;
    public double Height { get; init; } = 180;
    public Vector2 Offset { get; init; }
    [JsonIgnore]
    public double OffsetX { get => Offset.X; init => Offset = Offset with { X = value }; }
    [JsonIgnore]
    public double OffsetY { get => Offset.Y; init => Offset = Offset with { Y = value }; }
    public double Feather { get; init; }
    public bool Inverted { get; init; }
    public BezierPoint[] Points { get; init; } = [];
}
