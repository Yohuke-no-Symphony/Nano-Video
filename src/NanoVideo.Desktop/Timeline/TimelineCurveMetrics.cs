using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Timeline;

internal sealed class TimelineCurveMetrics
{
    public TimelineCurveMetrics(Keyframe[] keys)
    {
        var min = double.PositiveInfinity;
        var max = double.NegativeInfinity;
        var previous = double.NegativeInfinity;
        foreach (var key in keys)
        {
            if (key.Position < previous || !double.IsFinite(key.Position))
            {
                Ordered = false;
            }
            previous = key.Position;
            var value = key.NumericValue;
            for (var axis = 0; axis < value.Count; axis++)
            {
                min = Math.Min(min, value[axis]);
                max = Math.Max(max, value[axis]);
            }
        }
        Values = min == max ? (min - .5, 1) : (min, max - min);
    }

    public (double Min, double Span) Values { get; }
    public bool Ordered { get; } = true;
}
