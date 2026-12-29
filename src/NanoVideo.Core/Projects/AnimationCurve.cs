using System.Text.Json.Serialization;
using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

public sealed record AnimationCurve(string Property, Keyframe[] Keys)
{
    [JsonIgnore]
    public bool IsVector => Keys.Length > 0 && Keys[0].IsVector;

    [JsonIgnore]
    public DriverInterval? RuntimeInterval { get; init; }

    public bool AppliesAt(double time) => RuntimeInterval?.Contains(time) ?? true;

    public static double Sample(AnimationCurve[] curves, string property, double time, double fallback)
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

    public static Vector2 SampleVector(AnimationCurve[] curves, string property, double time, Vector2 fallback)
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

    public double Evaluate(double time)
    {
        var index = Lower(time);
        var a = Keys[index];
        if (a.IsVector)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidKeyframe"));
        }
        if (time <= a.Time || index == Keys.Length - 1)
        {
            return a.Value;
        }
        var b = Keys[index + 1];
        return Interpolate(a.Value, b.Value, a.Interpolation, a.OutTangent, b.InTangent, time - a.Time, b.Time - a.Time);
    }

    public Vector2 EvaluateVector(double time)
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

    public AnimationCurve Component(int axis) => new(Property, Keys.Select(k => k.Component(axis)).ToArray());

    /// <summary>按编辑容差选择最近的键，保留旧分量轨道合并后的相邻时间点。</summary>
    public Keyframe? KeyAt(double time)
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

    /// <summary>插入同一时刻的两个分量，不改变任一分量在该点前后的轨迹。</summary>
    public AnimationCurve InsertVectorKey(double time)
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
            return new(Property, [new(time, Keys[0].Vector), .. Keys]);
        }
        if (index == Keys.Length - 1)
        {
            var last = Keys[index] with { Interpolation = InterpolationKind.Linear, InterpolationY = InterpolationKind.Linear };
            return new(Property, [.. Keys.AsSpan(0, index), last, new(time, last.Vector)]);
        }
        var segment = new AnimationCurve(Property, [Keys[index], Keys[index + 1]]);
        var split = Combine(Property, segment.Component(0), segment.Component(1), default,
            [Keys[index].Time, time, Keys[index + 1].Time]);
        return new(Property, [.. Keys.AsSpan(0, index), .. split.Keys, .. Keys.AsSpan(index + 2)]);
    }

    /// <summary>用两个旧标量轨道的时间并集建立向量轨。缺少的分量使用静态值。</summary>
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
        return Combine(property, x, y, fallback, times);
    }

    private static AnimationCurve Combine(string property, AnimationCurve? x, AnimationCurve? y, Vector2 fallback, double[] times)
    {
        var xs = Split(x?.Keys ?? [], times, fallback.X);
        var ys = Split(y?.Keys ?? [], times, fallback.Y);
        var keys = new Keyframe[times.Length];
        for (var i = 0; i < times.Length; i++)
        {
            var a = xs[i];
            var b = ys[i];
            keys[i] = new(times[i], new Vector2(a.Value, b.Value))
            {
                Interpolation = a.Interpolation, InTangent = a.InTangent, OutTangent = a.OutTangent,
                InterpolationY = b.Interpolation, InTangentY = b.InTangent, OutTangentY = b.OutTangent
            };
            if (!keys[i].IsValid)
            {
                throw new InvalidDataException(LanguageCatalog.Get("SequenceInvalidKeyframe"));
            }
        }
        return new(property, keys);
    }

    private static Keyframe[] Split(Keyframe[] source, double[] times, double fallback)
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
                // 原曲线在尾键之后恒定，不能让尾键的出切线延伸到新增键。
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
            // 平滑段是首尾导数为零的 Hermite 段。拆分时从原段求导，避免重复拆分累积误差。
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

    private int Lower(double time)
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
            if (Keys[mid].Time <= time)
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
