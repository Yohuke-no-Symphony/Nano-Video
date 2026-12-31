using NanoVideo.Core.Frames;
using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

public sealed record VideoRange(VideoTime Start = default, VideoTime? End = null, bool RestartAnimation = false)
{
    public VideoTime Duration(VideoTime sourceLength)
    {
        var end = End ?? sourceLength;
        if (!double.IsFinite(Start) || !double.IsFinite(end) || Start < 0 || end > sourceLength + 1e-6 ||
            end <= Start && (Start != 0 || End.HasValue))
        {
            throw new InvalidDataException(LanguageCatalog.Get("VideoRangeInvalid"));
        }
        return end - Start;
    }

    public FrameContext Map(FrameContext frame, VideoTime sourceLength)
    {
        var local = frame.TimeSeconds;
        var source = local + Start;
        var length = Duration(sourceLength);
        var offset = RestartAnimation ? 0 : Start;
        var rate = frame.FrameRate;
        return frame with
        {
            FrameIndex = frame.FrameIndex + (long)Math.Floor(Math.BitIncrement(offset.TotalSeconds * rate.Numerator / rate.Denominator)),
            AnimationSeconds = local + offset,
            LocalSeconds = local,
            MediaSeconds = source,
            TimelineProgress = length > 0 ? Math.Clamp(local / length, 0, 1) : 0,
            SourceProgress = sourceLength > 0 ? Math.Clamp(source / sourceLength, 0, 1) : 0
        };
    }
}
