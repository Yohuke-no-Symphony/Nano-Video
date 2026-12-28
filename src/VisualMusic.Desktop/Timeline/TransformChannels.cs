using VisualMusic.Core.Projects;

namespace VisualMusic.Desktop.Timeline;

internal static class TransformChannels
{
    public static readonly string[] Properties = [nameof(ClipTransform.X), nameof(ClipTransform.Y),
        nameof(ClipTransform.ScaleX), nameof(ClipTransform.ScaleY), nameof(ClipTransform.Rotation),
        nameof(ClipTransform.AnchorX), nameof(ClipTransform.AnchorY), nameof(ClipTransform.Opacity)];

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
