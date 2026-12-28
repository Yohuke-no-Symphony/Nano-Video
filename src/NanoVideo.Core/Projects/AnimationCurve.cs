using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

public sealed record AnimationCurve(string Property, Keyframe[] Keys)
{
    public static double Sample(AnimationCurve[] curves, string property, double time, double fallback)
    {
        foreach (var curve in curves)
        {
            if (curve.Property == property && curve.Keys.Length > 0)
            {
                return curve.Evaluate(time);
            }
        }
        return fallback;
    }

    public double Evaluate(double time)
    {
        if (Keys.Length == 0)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("AnimationCurveEmpty"));
        }
        if (time <= Keys[0].Time)
        {
            return Keys[0].Value;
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
        var a = Keys[lo];
        if (hi == Keys.Length || a.Interpolation == InterpolationKind.Step)
        {
            return a.Value;
        }
        var b = Keys[hi];
        var span = b.Time - a.Time;
        var u = (time - a.Time) / span;
        var smooth = u * u * (3 - 2 * u);
        var value = a.Value + (b.Value - a.Value) * smooth;
        return a.Interpolation switch
        {
            InterpolationKind.Smooth => value,
            InterpolationKind.Cubic => value + span * u * (1 - u) * ((1 - u) * a.OutTangent - u * b.InTangent),
            _ => a.Value + (b.Value - a.Value) * u
        };
    }
}
