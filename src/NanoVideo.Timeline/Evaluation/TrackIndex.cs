using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

internal sealed class TrackIndex
{
    private readonly Clip[] clips;
    private readonly Dictionary<Guid, Transition> incoming;

    public TrackIndex(Track track, bool pictureVisible)
    {
        Track = track;
        PictureVisible = pictureVisible;
        clips = track.Clips.OrderBy(c => c.Start).ToArray();
        incoming = track.Transitions.ToDictionary(t => t.RightId);
    }

    public Track Track { get; }
    public bool PictureVisible { get; }

    public TrackSample? At(VideoTime time, PropertyFrame? properties)
    {
        var offset = TimelineEngine.UpperBound(clips, time, c => c.Start) - 1;
        var transform = properties?.Transform(Track.Id) ??
            TimelineEngine.TransformAt(Track.Transform, Track.Curves, time);
        if (offset < 0 || time >= clips[offset].End)
        {
            return Track.Kind == TrackKind.Group ? new(Track, [], null, 0, transform) : null;
        }
        var current = clips[offset];
        if (offset > 0 && time < clips[offset - 1].End && incoming.TryGetValue(current.Id, out var cut))
        {
            return new(Track, [Read(clips[offset - 1]), Read(current)], cut,
                Math.Clamp((time - current.Start) / cut.Duration, 0, 1), transform, PictureVisible);
        }
        return new(Track, [Read(current)], null, 0, transform, PictureVisible);

        ClipSample Read(Clip clip)
        {
            var local = time - clip.Start;
            var basis = properties?.Transform(clip.Id) ?? TimelineEngine.TransformAt(clip.Transform, clip.Curves, local);
            return new(clip, local, clip.SourceTime(time), ComponentMotion.Apply(clip, basis, local, properties));
        }
    }
}
