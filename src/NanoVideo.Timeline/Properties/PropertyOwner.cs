using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

internal sealed class PropertyOwner(Track track, Clip? clip, EffectInstance? effect, double localTime)
{
    private ClipTransform? sampled;

    internal string Name => clip?.Name ?? track.Name;
    internal double LocalTime => localTime;
    internal bool HasTransform => effect is null;
    internal Dictionary<string, PropertyDriver[]> Drivers =>
        effect is not null ? effect.Drivers : clip is not null ? clip.Drivers : track.Drivers;
    private AnimationCurve[] Curves => effect?.Curves ?? clip?.Curves ?? track.Curves;

    internal ClipTransform Transform =>
        sampled ??= TimelineEngine.TransformAt(clip?.Transform ?? track.Transform, Curves, LocalTime);

    internal PropertyValue? Manual(string property)
    {
        if (effect is null)
        {
            switch (property)
            {
                case nameof(ClipTransform.Position):
                    return Transform.Position;
                case nameof(ClipTransform.Anchor):
                    return Transform.Anchor;
                case nameof(ClipTransform.Scale):
                    return Transform.Scale;
                case nameof(ClipTransform.Rotation):
                    return Transform.Rotation;
                case nameof(ClipTransform.Opacity):
                    return Transform.Opacity;
                case nameof(Clip.Volume):
                    return AnimationCurve.Sample(Curves, property, LocalTime, clip?.Volume ?? track.Volume);
                case nameof(Clip.Focus) when clip is not null:
                    return AnimationCurve.SampleVector(Curves, property, LocalTime, clip.Focus);
            }
        }
        foreach (var curve in Curves)
        {
            if (curve.Property == property && curve.Keys.Length > 0)
            {
                return curve.IsVector ? new(curve.EvaluateVector(LocalTime)) : new(curve.Evaluate(LocalTime));
            }
        }
        if (effect is null)
        {
            return null;
        }
        if (effect.VectorParameters.TryGetValue(property, out var vector))
        {
            return vector;
        }
        if (effect.Parameters.TryGetValue(property, out var scalar))
        {
            return scalar;
        }
        if (effect.Material is { } material && material.Values.TryGetValue(property, out var values))
        {
            return PropertyValue.From(values);
        }
        return null;
    }
}
