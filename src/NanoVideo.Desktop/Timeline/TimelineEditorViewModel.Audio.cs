using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    private readonly Dictionary<Track, bool> audioAvailability = new(ReferenceEqualityComparer.Instance);
    private TimelineViewStore audioViews = new();

    public event Action? AudioViewChanged;
    public TimelineAudioView? AudioView { get; set; }
    public Func<Guid, bool>? CanRetryAudio { get; set; }
    public Action<Guid>? RetryAudio { get; set; }

    public void ConfigureAudioViews(string localDirectory, string projectFilePath)
    {
        SaveAudioViews();
        audioViews = new(localDirectory, projectFilePath);
        Rebuild();
    }

    public void SaveAudioViews() => audioViews.Save();

    public void SaveAudioViewsAs(string localDirectory, string projectFilePath)
    {
        SaveAudioViews();
        audioViews = new(localDirectory, projectFilePath, audioViews);
        SaveAudioViews();
    }

    private TimelineTrackView TrackView(Guid trackId) => audioViews.Get(document.TimelineId, trackId);

    public bool IsAudioExpanded(Guid trackId) => TrackView(trackId).Expanded;

    public TimelineAudioMode AudioMode(Guid trackId)
    {
        var view = TrackView(trackId);
        return view.Expanded ? view.Mode : TimelineAudioMode.Waveform;
    }

    public bool CanShowAudio(Track track)
    {
        if (!audioAvailability.TryGetValue(track, out var available))
        {
            available = track.Kind == TrackKind.Standard && track.Clips.Any(clip =>
                clip.AssetId is { } id && (clip.Kind == ClipKind.Audio ||
                    clip.Kind == ClipKind.Video && clip.IncludeAudio && Pipeline?.TrackLength(id) > 0));
            audioAvailability[track] = available;
        }
        return available;
    }

    public void ToggleAudioView(Guid trackId)
    {
        var view = TrackView(trackId);
        SetTrackView(trackId, view with { Expanded = !view.Expanded });
    }

    public void SetAudioMode(Guid trackId, TimelineAudioMode mode) =>
        SetTrackView(trackId, TrackView(trackId) with { Expanded = true, Mode = mode });

    public double ResizeTrack(Guid trackId, double delta)
    {
        var view = TrackView(trackId).Resize(delta);
        SetTrackView(trackId, view);
        return view.Height;
    }

    private void SetTrackView(Guid trackId, TimelineTrackView view)
    {
        var previous = TrackView(trackId);
        if (view == previous)
        {
            return;
        }
        audioViews.Set(document.TimelineId, trackId, view);
        Rebuild();
        if (view.Expanded != previous.Expanded || view.Mode != previous.Mode)
        {
            AudioViewChanged?.Invoke();
        }
    }
}
