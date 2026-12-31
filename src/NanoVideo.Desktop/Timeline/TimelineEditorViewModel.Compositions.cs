using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineEditorViewModel
{
    public event Action<Guid, Guid[]>? ExtractCompositionRequested;
    public event Action<Guid>? DetachCompositionRequested;
    internal event Action<Guid>? EnterCompositionRequested;
    internal event Action<Guid>? ReturnToCompositionRequested;
    internal CompositionVisit[] Ancestors { get; private set; } = [];

    internal void EnterComposition(Guid id) => EnterCompositionRequested?.Invoke(id);

    internal void ReturnToComposition(Guid id) => ReturnToCompositionRequested?.Invoke(id);

    internal void SetAncestors(CompositionVisit[] path)
    {
        if (Ancestors.Length == 0 && path.Length == 0)
        {
            return;
        }
        Ancestors = path;
        LayoutChanged?.Invoke();
    }

    internal CompositionVisit CaptureVisit(double offset) =>
        new(Document.TimelineId, Selection, [.. selectedClips], [.. selectedKeys], filter, CurveAxis, offset);

    internal void RestoreVisit(CompositionVisit visit)
    {
        if (Document.TimelineId != visit.TimelineId)
        {
            return;
        }
        if (visit.Filter is { } id && Sequence.Tracks.Any(track => track.Id == id))
        {
            filter = id;
            Rebuild();
        }
        if (!HasSelection(visit.Selection))
        {
            return;
        }
        selectedClips.Clear();
        selectedKeys.Clear();
        selectedClips.UnionWith(visit.Clips);
        selectedClips.IntersectWith(Sequence.Tracks.SelectMany(track => track.Clips).Select(clip => clip.Id));
        selectedKeys.UnionWith(visit.Keys.Where(HasSelection));
        ActivateSelection(visit.Selection);
        CurveAxis = visit.CurveAxis;
    }

    internal (TimelineMarker Marker, double Offset)? AlignmentPoint(Clip clip)
    {
        if (clip.CompositionId is not { } id ||
            Document.Timelines.FirstOrDefault(timeline => timeline.Id == id) is not { } child)
        {
            return null;
        }
        return AlignmentPoint(child, clip);
    }

    internal (TimelineMarker Marker, double Offset)? AlignmentPoint(TimelineDocument child, Clip? clip = null)
    {
        if (child.Sequence.AlignmentMarkerId is not { } id ||
            child.Sequence.Markers.FirstOrDefault(item => item.Id == id && item.Kind == MarkerKind.Point) is not { } marker)
        {
            return null;
        }
        var local = marker.Start - child.Range.Start;
        var offset = (local - (clip?.SourceIn ?? 0)) / (clip?.Speed ?? 1);
        // Match the half-open source interval used for frame evaluation. A held last frame never repeats a marker.
        if (offset < 0 || !double.IsFinite(offset) || clip is not null && offset >= clip.Duration ||
            local < 0 || local >= CompositionDuration(child))
        {
            return null;
        }
        return (marker, offset);
    }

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
