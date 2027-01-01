using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Rendering;

internal readonly record struct PreviewSlot(long Index, FrameRate Rate)
{
    internal VideoTime Seconds => VideoTime.FromFrames(Index, Rate);
    // Match FrameRate.FrameAt even when one frame duration multiplied by N
    // is a representable double below N divided by the frame rate.
    internal bool IsDue(double position) =>
        Math.BitIncrement(position * Rate.Numerator / Rate.Denominator) >= Index;

    internal double Interval => (double)Rate.Denominator / Rate.Numerator;
}
