using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Rendering;

internal readonly record struct PreviewSlot(long Index, FrameRate Rate)
{
    internal VideoTime Seconds => VideoTime.FromFrames(Index, Rate);
    internal double Interval => (double)Rate.Denominator / Rate.Numerator;
}
