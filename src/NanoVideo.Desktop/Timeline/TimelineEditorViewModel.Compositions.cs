using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    public event Action<Guid, Guid[]>? ExtractCompositionRequested;
    public event Action<Guid>? DetachCompositionRequested;

    public bool CanExtractTrack(Track track)
    {
        if (track.Kind != TrackKind.Group)
        {
            return track.Clips.Any(c => c.HasPicture || c.HasSound);
        }
        return Sequence.Tracks.Any(t => t.Clips.Any(c => c.HasPicture || c.HasSound) &&
            Sequence.Hierarchy(t).Any(parent => parent.Id == track.Id));
    }

    public void ExtractComposition(Guid trackId, Guid[] clipIds) => ExtractCompositionRequested?.Invoke(trackId, clipIds);

    public void DetachComposition(Guid id) => DetachCompositionRequested?.Invoke(id);
}
