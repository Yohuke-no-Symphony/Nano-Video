namespace VisualMusic.Core.Projects;

public sealed record TimelineSequence
{
    public Track[] Tracks { get; init; } = [];
    public TimelineMarker[] Markers { get; init; } = [];

    public IEnumerable<Track> Hierarchy(Track track)
    {
        for (var depth = 0; depth <= Tracks.Length; depth++)
        {
            yield return track;
            if (track.ParentId is not { } parent)
            {
                yield break;
            }
            track = Array.Find(Tracks, t => t.Id == parent && t.Kind == TrackKind.Group)
                ?? throw new InvalidDataException("轨道组不存在。");
        }
        throw new InvalidDataException("轨道组存在循环引用。");
    }

    public IEnumerable<Track> AudibleTracks()
    {
        var solo = Tracks.Any(t => t.Solo && t.Kind is TrackKind.Audio or TrackKind.Group);
        return Tracks.Where(t => t.Kind == TrackKind.Audio && !Hierarchy(t).Any(p => p.Muted)
            && (!solo || Hierarchy(t).Any(p => p.Solo)));
    }
}
