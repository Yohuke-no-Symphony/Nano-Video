using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Timeline;

internal static class TransformChannels
{
    public static readonly string[] Properties = [nameof(ClipTransform.Position), nameof(ClipTransform.Scale),
        nameof(ClipTransform.Rotation), nameof(ClipTransform.Anchor), nameof(ClipTransform.Opacity)];

    public static bool IsVector(string? property) => property is nameof(ClipTransform.Position) or
        nameof(ClipTransform.Scale) or nameof(ClipTransform.Anchor);

    public static Vector2 VectorValue(ClipTransform value, string property) => property switch
    {
        nameof(value.Position) => value.Position,
        nameof(value.Scale) => value.Scale,
        nameof(value.Anchor) => value.Anchor,
        _ => throw new ArgumentException(property)
    };

    public static ClipTransform With(ClipTransform value, string property, Vector2 vector) => property switch
    {
        nameof(value.Position) => value with { Position = vector },
        nameof(value.Scale) => value with { Scale = vector },
        nameof(value.Anchor) => value with { Anchor = vector },
        _ => throw new ArgumentException(property)
    };

    public static double Value(ClipTransform value, string property) => property switch
    {
        nameof(value.X) => value.X,
        nameof(value.Y) => value.Y,
        nameof(value.ScaleX) => value.ScaleX,
        nameof(value.ScaleY) => value.ScaleY,
        nameof(value.Rotation) => value.Rotation,
        nameof(value.AnchorX) => value.AnchorX,
        nameof(value.AnchorY) => value.AnchorY,
        nameof(value.Opacity) => value.Opacity,
        _ => throw new ArgumentException(property)
    };

    public static ClipTransform With(ClipTransform value, string property, double number) => property switch
    {
        nameof(value.X) => value with { X = number },
        nameof(value.Y) => value with { Y = number },
        nameof(value.ScaleX) => value with { ScaleX = number },
        nameof(value.ScaleY) => value with { ScaleY = number },
        nameof(value.Rotation) => value with { Rotation = number },
        nameof(value.AnchorX) => value with { AnchorX = number },
        nameof(value.AnchorY) => value with { AnchorY = number },
        nameof(value.Opacity) => value with { Opacity = Math.Clamp(number, 0, 1) },
        _ => throw new ArgumentException(property)
    };
}
