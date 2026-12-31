using System.Text.Json.Serialization;
using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

public sealed record AnimationCurve(string Property, Keyframe[] Keys)
{
    [JsonIgnore]
    public bool IsVector => Keys.Length > 0 && Keys[0].IsVector;

    [JsonIgnore]
    public int Channels => Keys.Length > 0 ? Keys[0].Channels : 0;

    [JsonIgnore]
    public DriverInterval? RuntimeInterval { get; init; }

    public bool AppliesAt(VideoTime time) => RuntimeInterval?.Contains(time) ?? true;

    public static double Sample(AnimationCurve[] curves, string property, VideoTime time, double fallback)
    {
        foreach (var curve in curves)
        {
            if (curve.Property == property && curve.Keys.Length > 0 && curve.AppliesAt(time))
            {
                return curve.Evaluate(time);
            }
        }
        return fallback;
    }

    public static Vector2 SampleVector(AnimationCurve[] curves, string property, VideoTime time, Vector2 fallback)
    {
        foreach (var curve in curves)
        {
            if (curve.Property == property && curve.Keys.Length > 0 && curve.AppliesAt(time))
            {
                return curve.EvaluateVector(time);
            }
        }
        return fallback;
    }

    public static PropertyValue SampleValue(AnimationCurve[] curves, string property, VideoTime time, PropertyValue fallback)
    {
        foreach (var curve in curves)
        {
            if (curve.Property == property && curve.Keys.Length > 0 && curve.AppliesAt(time))
            {
                if (curve.Channels != fallback.Count)
                {
                    throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidKeyframe"));
                }
                return curve.EvaluateValue(time);
            }
        }
        return fallback;
    }

    public double Evaluate(VideoTime time) => EvaluatePosition(time.TotalSeconds);

    public double EvaluatePosition(double position)
    {
        var index = Lower(position);
        var a = Keys[index];
        if (a.IsVector)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidKeyframe"));
        }
        if (position <= a.Position || index == Keys.Length - 1)
        {
            return a.Value;
        }
        var b = Keys[index + 1];
        return Interpolate(a.Value, b.Value, a.Interpolation, a.OutTangent, b.InTangent,
            position - a.Position, b.Position - a.Position);
    }

    public Vector2 EvaluateVector(VideoTime time)
    {
        var index = Lower(time);
        var a = Keys[index];
        if (time <= a.Time || index == Keys.Length - 1)
        {
            return a.Vector;
        }
        var b = Keys[index + 1];
        var dt = time - a.Time;
        var span = b.Time - a.Time;
        return new(
            Interpolate(a.Vector.X, b.Vector.X, a.Interpolation, a.OutTangent, b.InTangent, dt, span),
            Interpolate(a.Vector.Y, b.Vector.Y, a.InterpolationY, a.OutTangentY, b.InTangentY, dt, span));
    }

    public PropertyValue EvaluateValue(VideoTime time) => Channels switch
    {
        3 => new(EvaluateVector3(time)),
        2 => new(EvaluateVector(time)),
        _ => new(Evaluate(time))
    };

    public Vector3 EvaluateVector3(VideoTime time)
    {
        var index = Lower(time);
        var a = Keys[index];
        var from = a.NumericValue.Vector3;
        if (time <= a.Time || index == Keys.Length - 1)
        {
            return from;
        }
        var b = Keys[index + 1];
        var to = b.NumericValue.Vector3;
        var dt = time - a.Time;
        var span = b.Time - a.Time;
        return new(
            Interpolate(from.X, to.X, a.Interpolation, a.OutTangent, b.InTangent, dt, span),
            Interpolate(from.Y, to.Y, a.InterpolationY, a.OutTangentY, b.InTangentY, dt, span),
            Interpolate(from.Z, to.Z, a.InterpolationZ, a.OutTangentZ, b.InTangentZ, dt, span));
    }

    public AnimationCurve Component(int axis) => new(Property, Keys.Select(k => k.Component(axis)).ToArray());

    /// <summary>Selects the nearest key within editing tolerance, preserving adjacent times when merging legacy component tracks.</summary>
    public Keyframe? KeyAt(VideoTime time)
    {
        if (Keys.Length == 0)
        {
            return null;
        }
        var index = Lower(time);
        if (index + 1 < Keys.Length && Math.Abs(Keys[index + 1].Time - time) < Math.Abs(Keys[index].Time - time))
        {
            index++;
        }
        return Math.Abs(Keys[index].Time - time) <= 1e-7 ? Keys[index] : null;
    }

    /// <summary>Inserts all components at the same time while preserving the curves on both sides.</summary>
    public AnimationCurve InsertVectorKey(VideoTime time)
    {
        if (!double.IsFinite(time) || !IsVector)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidKeyframe"));
        }
        var index = Lower(time);
        if (Math.Abs(Keys[index].Time - time) <= 1e-7 ||
            index + 1 < Keys.Length && Math.Abs(Keys[index + 1].Time - time) <= 1e-7)
        {
            return this;
        }
        if (time < Keys[0].Time)
        {
            return new(Property, [Keyframe.FromValue(time, Keys[0].NumericValue), .. Keys]);
        }
        if (index == Keys.Length - 1)
        {
            var last = Keys[index] with
            {
                Interpolation = InterpolationKind.Linear, InterpolationY = InterpolationKind.Linear,
                InterpolationZ = InterpolationKind.Linear
            };
            return new(Property, [.. Keys.AsSpan(0, index), last, Keyframe.FromValue(time, last.NumericValue)]);
        }
        var segment = new AnimationCurve(Property, [Keys[index], Keys[index + 1]]);
        var split = Combine(Property, Enumerable.Range(0, Channels).Select(segment.Component).ToArray(),
            Keys[index].NumericValue, [Keys[index].Time, time, Keys[index + 1].Time]);
        return new(Property, [.. Keys.AsSpan(0, index), .. split.Keys, .. Keys.AsSpan(index + 2)]);
    }

    /// <summary>Builds a vector track from the union of key times on two legacy scalar tracks. Uses static values for missing components.</summary>
    public static AnimationCurve Merge(string property, AnimationCurve? x, AnimationCurve? y, Vector2 fallback)
    {
        static void Check(AnimationCurve? curve)
        {
            var previous = double.NegativeInfinity;
            foreach (var key in curve?.Keys ?? [])
            {
                if (key is null || key.IsVector || !key.IsValid || key.Time <= previous)
                {
                    throw new InvalidDataException(LanguageCatalog.Get("SequenceInvalidKeyframe"));
                }
                previous = key.Time;
            }
        }
        Check(x);
        Check(y);
        var times = (x?.Keys ?? []).Concat(y?.Keys ?? []).Select(k => k.Time).Distinct().Order().ToArray();
        return Combine(property, [x, y], fallback, times);
    }

    private static AnimationCurve Combine(string property, AnimationCurve?[] components, PropertyValue fallback, VideoTime[] times)
    {
        var keys = times.Select(time => Keyframe.FromValue(time, fallback)).ToArray();
        for (var axis = 0; axis < components.Length; axis++)
        {
            var split = Split(components[axis]?.Keys ?? [], times, fallback[axis]);
            for (var i = 0; i < times.Length; i++)
            {
                keys[i] = keys[i].WithComponent(axis, split[i]);
            }
        }
        if (keys.Any(key => !key.IsValid))
        {
            throw new InvalidDataException(LanguageCatalog.Get("SequenceInvalidKeyframe"));
        }
        return new(property, keys);
    }

    private static Keyframe[] Split(Keyframe[] source, VideoTime[] times, double fallback)
    {
        var keys = new Keyframe[times.Length];
        var next = 0;
        for (var i = 0; i < times.Length; i++)
        {
            var time = times[i];
            if (next < source.Length && source[next].Time == time)
            {
                var key = source[next];
                if (next > 0 && source[next - 1].Interpolation == InterpolationKind.Smooth &&
                    keys[i - 1].Time != source[next - 1].Time)
                {
                    key = key with { InTangent = 0 };
                }
                keys[i] = key;
                next++;
                continue;
            }
            if (next == 0)
            {
                keys[i] = new(time, source.Length == 0 ? fallback : source[0].Value);
                continue;
            }
            var a = source[next - 1];
            if (next == source.Length)
            {
                // The curve is constant after the last key. Keep its outgoing tangent from extending to the new key.
                keys[i - 1] = keys[i - 1] with { Interpolation = InterpolationKind.Linear };
                keys[i] = new(time, a.Value);
                continue;
            }
            var b = source[next];
            var span = b.Time - a.Time;
            var dt = time - a.Time;
            var value = Interpolate(a.Value, b.Value, a.Interpolation, a.OutTangent, b.InTangent, dt, span);
            if (a.Interpolation is InterpolationKind.Step or InterpolationKind.Linear)
            {
                keys[i] = new(time, value) { Interpolation = a.Interpolation };
                continue;
            }
            // Smooth segments use Hermite interpolation with zero endpoint derivatives. Differentiate the original segment to avoid drift across repeated splits.
            var cubic = a.Interpolation == InterpolationKind.Cubic;
            var u = dt / span;
            var slope = 6 * u * (1 - u) * (b.Value - a.Value) / span;
            if (cubic)
            {
                slope += (1 - u) * (1 - 3 * u) * a.OutTangent + u * (3 * u - 2) * b.InTangent;
            }
            else if (keys[i - 1].Time == a.Time)
            {
                keys[i - 1] = keys[i - 1] with { Interpolation = InterpolationKind.Cubic, OutTangent = 0 };
            }
            keys[i] = new(time, value) { Interpolation = InterpolationKind.Cubic, InTangent = slope, OutTangent = slope };
        }
        return keys;
    }

    private int Lower(double position)
    {
        if (Keys.Length == 0)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("AnimationCurveEmpty"));
        }
        var lo = 0;
        var hi = Keys.Length;
        while (lo + 1 < hi)
        {
            var mid = (lo + hi) / 2;
            if (Keys[mid].Position <= position)
            {
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }
        return lo;
    }

    private static double Interpolate(double a, double b, InterpolationKind mode, double from, double to, double dt, double span)
    {
        if (mode == InterpolationKind.Step)
        {
            return a;
        }
        var u = dt / span;
        var smooth = u * u * (3 - 2 * u);
        var value = a + (b - a) * smooth;
        return mode switch
        {
            InterpolationKind.Smooth => value,
            InterpolationKind.Cubic => value + span * u * (1 - u) * ((1 - u) * from - u * to),
            _ => a + (b - a) * u
        };
    }
}
