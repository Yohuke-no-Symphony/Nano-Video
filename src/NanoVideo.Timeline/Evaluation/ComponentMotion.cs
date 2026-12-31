using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

/// <summary>Evaluates additional motion at the given local time. Preserves the original Transform and layout style.</summary>
public static class ComponentMotion
{
    public static ClipTransform Apply(Clip clip, ClipTransform transform, double local, PropertyFrame? frame)
    {
        var delta = default(Vector2);
        foreach (var effect in clip.Effects)
        {
            if (effect.Role == EffectRole.PositionMotion && effect.ActiveAt(local))
            {
                delta += Sample(effect, local, frame).At(0).Offset;
            }
        }
        return delta == default ? transform : transform with { Position = transform.Position + delta };
    }

    public static Func<int, GlyphTransform>? Text(Clip clip, double local, PropertyFrame? frame)
    {
        if (clip.Kind != ClipKind.Text || clip.Effects.Length == 0)
        {
            return null;
        }
        var samples = clip.Effects.Where(e => e.Role == EffectRole.TextMotion && e.ActiveAt(local))
            .Select(e => Sample(e, local, frame)).ToArray();
        if (samples.Length == 0)
        {
            return null;
        }
        return index =>
        {
            var result = GlyphTransform.Identity;
            foreach (var motion in samples)
            {
                var value = motion.At(index);
                result = new(result.Offset + value.Offset, result.Rotation + value.Rotation,
                    result.Scale * value.Scale, result.Opacity * value.Opacity);
            }
            return result;
        };
    }

    /// <summary>Samples cue curves by logical UTF-16 offset, independently of visual order and line layout.</summary>
    public static Func<int, GlyphTransform>? Timing(Clip clip, double local)
    {
        if (clip.Text is not { Timing.Length: > 0 } text)
        {
            return null;
        }
        var time = (local + clip.LocalOffset) * clip.Speed;
        return offset =>
        {
            var first = 0;
            var last = text.Timing.Length;
            while (first < last)
            {
                var mid = first + (last - first) / 2;
                if (text.Timing[mid].End <= offset)
                {
                    first = mid + 1;
                }
                else
                {
                    last = mid;
                }
            }
            if (first >= text.Timing.Length || text.Timing[first].Start > offset)
            {
                return GlyphTransform.Identity;
            }
            var cue = text.Timing[first];
            var progress = Math.Clamp((time - cue.StartSeconds) / (cue.EndSeconds - cue.StartSeconds), 0, 1);
            var curves = text.CueMotions.Length > 0 ? text.CueMotions[cue.Motion] : [];
            return new(AnimationCurve.SampleVector(curves, nameof(GlyphTransform.Offset), progress, default),
                AnimationCurve.Sample(curves, nameof(GlyphTransform.Rotation), progress, 0),
                AnimationCurve.SampleVector(curves, nameof(GlyphTransform.Scale), progress, new(1, 1)),
                Math.Clamp(AnimationCurve.Sample(curves, nameof(GlyphTransform.Opacity), progress, progress * 4), 0, 1));
        };
    }

    private static MotionSample Sample(EffectInstance effect, double local, PropertyFrame? frame)
    {
        var time = local - effect.Start;
        double Number(string key, double fallback = 0)
        {
            var value = AnimationCurve.Sample(effect.Curves, key, time, effect.Parameters.GetValueOrDefault(key, fallback));
            return frame?.Read(effect.Id, key, value).Scalar ?? value;
        }
        Vector2 Vector(string key, Vector2 fallback = default)
        {
            var value = AnimationCurve.SampleVector(effect.Curves, key, time, effect.VectorParameters.GetValueOrDefault(key, fallback));
            return frame?.Read(effect.Id, key, value).Vector ?? value;
        }

        var text = effect.Role == EffectRole.TextMotion;
        return new(Vector("Offset"), Vector("Amplitude"), Number("Phase") + (time + effect.SimulationOffset) * Number("Frequency"),
            text ? Number("Stagger") : 0, text ? Number("Rotation") : 0,
            text ? Vector("Scale", new(1, 1)) : new(1, 1), text ? Math.Clamp(Number("Opacity", 1), 0, 1) : 1);
    }
}
