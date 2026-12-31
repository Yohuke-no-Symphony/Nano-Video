using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

internal sealed class PropertyOwner(Track track, Clip? clip, EffectInstance? effect, VideoTime time, VideoTime start = default)
{
    private ClipTransform? sampled;

    internal string Name => clip?.Name ?? track.Name;
    internal VideoTime Start => start;
    internal VideoTime LocalTime => time - start;
    internal bool HasTransform => effect is null;
    internal Dictionary<string, PropertyDriver[]> Drivers =>
        effect is not null ? effect.Drivers : clip is not null ? clip.Drivers : track.Drivers;
    internal Dictionary<string, PropertyBake[]> Bakes =>
        effect is not null ? effect.Bakes : clip is not null ? clip.Bakes : track.Bakes;

    internal PropertyBake? BakeAt(string property, int? channels = null)
    {
        if (Bakes.TryGetValue(property, out var layers))
        {
            foreach (var layer in layers)
            {
                // Compare boundaries in composition time to keep 2.3 minus 2 from falling inside [0.1, 0.3) through rounding.
                if ((!channels.HasValue || layer.Channels.Length == channels) &&
                    time >= start + layer.Range.In && time < start + layer.Range.Out)
                {
                    return layer;
                }
            }
        }
        return null;
    }

    private AnimationCurve[] Curves => effect?.Curves ?? clip?.Curves ?? track.Curves;

    internal ClipTransform Transform =>
        sampled ??= TimelineEngine.TransformAt(clip?.Transform ?? track.Transform, Curves, LocalTime);

    internal PropertyValue? Manual(string property, int? channels = null)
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
            if (curve.Property == property && curve.Keys.Length > 0 && curve.AppliesAt(LocalTime) &&
                (!channels.HasValue || curve.Channels == channels))
            {
                return curve.EvaluateValue(LocalTime);
            }
        }
        if (effect is null)
        {
            if (clip is not null && TimelineBlackboard.TryGetId(property, out var variableId))
            {
                return clip.BlackboardInputs.GetValueOrDefault(variableId)?.Value;
            }
            return null;
        }
        if (channels is null or 2 && effect.VectorParameters.TryGetValue(property, out var vector))
        {
            return vector;
        }
        if (channels is null or 1 && effect.Parameters.TryGetValue(property, out var scalar))
        {
            return scalar;
        }
        if (effect.ExtendedParameters is { } extended && extended.TryGetValue(property, out var extra) &&
            (!channels.HasValue || channels == extra.Count))
        {
            return extra;
        }
        if (effect.Material is { } material && material.Values.TryGetValue(property, out var values) &&
            (!channels.HasValue || values.Length == channels))
        {
            return PropertyValue.From(values);
        }
        return null;
    }
}
