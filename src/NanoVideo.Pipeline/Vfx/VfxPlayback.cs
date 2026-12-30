using NanoVideo.Core.Projects;
using NanoVideo.Core.Vfx;
using NanoVideo.Graph;

namespace NanoVideo.Pipeline;

internal sealed class VfxPlayback(FramePreview? revision, EffectInstance effect, VfxProgram program)
{
    private readonly Dictionary<Guid, double[]> events = [];
    public FramePreview? Revision { get; } = revision;
    public EffectInstance Effect { get; } = effect;
    public VfxProgram Program { get; } = program;
    public VfxSimulation Simulation { get; } = new();
    public Clip? Source { get; init; }
    public Clip? Painted { get; set; }
    public VfxMask? ContentMask { get; set; }

    public double[] Events(Guid id, Func<IEnumerable<double>> read)
    {
        if (!events.TryGetValue(id, out var sorted))
        {
            events.Add(id, sorted = read().Order().ToArray());
        }
        return sorted;
    }

    public static int Count(double[] events, double from, double to)
    {
        int UpperBound(double time)
        {
            var lo = 0;
            var hi = events.Length;
            while (lo < hi)
            {
                var mid = lo + (hi - lo) / 2;
                if (events[mid] <= time)
                {
                    lo = mid + 1;
                }
                else
                {
                    hi = mid;
                }
            }
            return lo;
        }
        return UpperBound(to) - UpperBound(from);
    }
}
