using System.Text.Json.Serialization;

namespace NanoVideo.Desktop.Timeline;

internal sealed record TimelineTrackView
{
    public const double DEFAULT_HEIGHT = 46;
    public const double MAX_HEIGHT = 1024;
    public static TimelineTrackView Default { get; } = new();

    public TimelineAudioMode Mode { get; init; } = TimelineAudioMode.Split;
    public bool Expanded { get; init; }
    public double CompactHeight { get; init; } = DEFAULT_HEIGHT;
    public double ExpandedHeight { get; init; } = 156;

    [JsonIgnore]
    public double Height => Expanded ? ExpandedHeight : CompactHeight;

    public bool IsValid() => Enum.IsDefined(Mode) &&
        CompactHeight is >= DEFAULT_HEIGHT and <= MAX_HEIGHT &&
        ExpandedHeight is >= DEFAULT_HEIGHT and <= MAX_HEIGHT;

    public TimelineTrackView Resize(double delta)
    {
        var height = Math.Clamp(Height * Math.Pow(1.2, delta), DEFAULT_HEIGHT, MAX_HEIGHT);
        return Expanded ? this with { ExpandedHeight = height } : this with { CompactHeight = height };
    }
}
