using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Rendering;

internal readonly record struct PreviewSlot(long Index, FrameRate Rate)
{
    internal double Seconds => Index * (double)Rate.Denominator / Rate.Numerator;
    internal double Interval => (double)Rate.Denominator / Rate.Numerator;
}
