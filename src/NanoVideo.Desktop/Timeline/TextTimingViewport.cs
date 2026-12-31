using NanoVideo.Core.Projects;
using CommunityToolkit.Mvvm.ComponentModel;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TextTimingViewport : ObservableObject
{
    [ObservableProperty] private bool link = true;
    [ObservableProperty] private bool snap = true;
    [ObservableProperty] private bool showWaveform;
    [ObservableProperty] private TimelineRange range;
    [ObservableProperty] private int audioTrack;

    public Guid ClipId { get; private set; }

    public void Bind(Guid clipId, VideoTime duration)
    {
        var current = new TimelineRange(duration, 0, duration);
        Range = clipId == ClipId && Range.Duration == duration ? Range : current;
        ClipId = clipId;
    }
}
