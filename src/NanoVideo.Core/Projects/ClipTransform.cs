using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

[NanoVideo.Core.Scripting.DisallowMultipleComponent]
public sealed record ClipTransform : ClipComponent
{
    public Vector2 Position { get; init; }
    public Vector2 Scale { get; init; } = new(1, 1);
    public Vector2 Anchor { get; init; } = new(.5, .5);
    public double Rotation { get; init; }
    public double Opacity { get; init; } = 1;
    public BlendMode BlendMode { get; init; }

    [JsonIgnore]
    public double X { get => Position.X; init => Position = Position with { X = value }; }
    [JsonIgnore]
    public double Y { get => Position.Y; init => Position = Position with { Y = value }; }
    [JsonIgnore]
    public double ScaleX { get => Scale.X; init => Scale = Scale with { X = value }; }
    [JsonIgnore]
    public double ScaleY { get => Scale.Y; init => Scale = Scale with { Y = value }; }
    [JsonIgnore]
    public double AnchorX { get => Anchor.X; init => Anchor = Anchor with { X = value }; }
    [JsonIgnore]
    public double AnchorY { get => Anchor.Y; init => Anchor = Anchor with { Y = value }; }
}
