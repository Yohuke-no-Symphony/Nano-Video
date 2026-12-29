using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    private readonly HashSet<Guid> beatClips = [];
    private readonly HashSet<Guid> beatChapters = [];
    private readonly HashSet<TimelineSelection> beatKeys = [];

    public BeatFollowTargets BeatTargets => new([.. beatClips], [.. beatChapters],
        beatKeys.Select(key => key.Address).ToArray());

    public bool FollowingSelection => selectedKeys.Count > 0 ? selectedKeys.IsSubsetOf(beatKeys) :
        selectedClips.Count > 0 ? selectedClips.IsSubsetOf(beatClips) :
        Selection.MarkerId is { } marker && beatChapters.Contains(marker);

    public bool CanToggleFollow
    {
        get
        {
            if (selectedClips.Count == 0 && selectedKeys.Count == 0)
            {
                return Selection.MarkerId is { } id && Sequence.Markers.Any(m => m.Id == id && m.Kind == MarkerKind.Chapter);
            }
            var tracks = Sequence.Tracks.Where(track => track.Clips.Any(clip => selectedClips.Contains(clip.Id)) ||
                selectedKeys.Any(key => key.TrackId == track.Id));
            return tracks.Any() && !tracks.Any(track => TimelineProperties.IsLocked(Sequence, track));
        }
    }

    public void ToggleFollow()
    {
        if (!CanToggleFollow)
        {
            return;
        }
        var remove = FollowingSelection;
        if (selectedKeys.Count > 0)
        {
            if (remove)
            {
                beatKeys.ExceptWith(selectedKeys);
            }
            else
            {
                beatKeys.UnionWith(selectedKeys);
            }
        }
        else if (selectedClips.Count > 0)
        {
            if (remove)
            {
                beatClips.ExceptWith(selectedClips);
            }
            else
            {
                beatClips.UnionWith(selectedClips);
            }
        }
        else if (Selection.MarkerId is { } id && Sequence.Markers.Any(m => m.Id == id && m.Kind == MarkerKind.Chapter))
        {
            if (!beatChapters.Add(id))
            {
                beatChapters.Remove(id);
            }
        }
    }

    public void ClearBeatTargets()
    {
        beatClips.Clear();
        beatChapters.Clear();
        beatKeys.Clear();
    }

    private void RefreshBeatTargets()
    {
        if (beatClips.Count > 0)
        {
            beatClips.IntersectWith(Sequence.Tracks.SelectMany(track => track.Clips).Select(clip => clip.Id));
        }
        if (beatChapters.Count > 0)
        {
            beatChapters.IntersectWith(Sequence.Markers.Where(marker => marker.Kind == MarkerKind.Chapter)
                .Select(marker => marker.Id));
        }
        beatKeys.RemoveWhere(key => !HasSelection(key));
    }
}
