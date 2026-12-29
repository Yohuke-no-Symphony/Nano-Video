namespace NanoVideo.Media;

internal sealed class BeatLink(int first, int last, int intervals, double period, double score, BeatLink? previous)
{
    internal int First { get; } = first;
    internal int Last { get; } = last;
    internal int Intervals { get; } = intervals;
    internal double Period { get; } = period;
    internal double Score { get; } = score;
    internal BeatLink? Previous { get; } = previous;
}
