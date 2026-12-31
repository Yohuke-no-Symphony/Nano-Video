using NanoVideo.Localization;

namespace NanoVideo.Core.Projects;

public sealed record TimelineSequence
{
    public TimelineBlackboard Blackboard { get; init; } = new();
    public Guid? AlignmentMarkerId { get; init; }
    public CompositionParameter[] Parameters { get; init; } = [];
    public Track[] Tracks { get; init; } = [];
    public TimelineMarker[] Markers { get; init; } = [];
    public MusicController[] Controllers { get; init; } = [];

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
                ?? throw new InvalidDataException(LanguageCatalog.Get("TrackGroupNotFound"));
        }
        throw new InvalidDataException(LanguageCatalog.Get("TrackGroupCircularReference"));
    }

    public IEnumerable<Track> AudibleTracks()
    {
        var sources = Tracks.Where(t => t.Kind == TrackKind.Standard && t.Clips.Any(c => c.HasSound))
            .Select(t => (Track: t, Parents: Hierarchy(t).ToArray())).ToArray();
        var solo = sources.Any(s => s.Parents.Any(t => t.Solo));
        return sources.Where(s => !s.Parents.Any(t => t.Muted) && (!solo || s.Parents.Any(t => t.Solo)))
            .Select(s => s.Track);
    }
}
