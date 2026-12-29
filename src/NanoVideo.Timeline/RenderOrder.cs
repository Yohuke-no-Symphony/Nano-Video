using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

public sealed class RenderOrder
{
    private readonly Dictionary<Guid, int> queues = [];
    private readonly Func<Guid, int?> material;

    public RenderOrder(TimelineSequence sequence, Func<Guid, int?>? material = null)
    {
        this.material = material ?? (_ => null);
        foreach (var group in sequence.Tracks.Reverse().GroupBy(t => t.ParentId))
        {
            var index = 0;
            foreach (var track in group)
            {
                queues[track.Id] = ++index * 100;
            }
        }
    }

    public int Automatic(Track track) => queues[track.Id];

    public int Resolve(Track track, Clip? clip) => clip?.RenderQueue ?? track.RenderQueue ??
        (clip?.QueueSourceId is { } id && clip.Effects.Any(e => e.Material?.MaterialId == id) ? material(id) : null) ??
        Automatic(track);

    public IEnumerable<TrackSample> FrontToBack(TimelineSample sample)
    {
        var layers = sample.Tracks.Where(t => t.PictureVisible).OrderByDescending(Resolve).ToLookup(t => t.Track.ParentId);
        IEnumerable<TrackSample> Group(Guid? parent)
        {
            foreach (var item in layers[parent])
            {
                if (item.Track.Kind == TrackKind.Group)
                {
                    foreach (var child in Group(item.Track.Id))
                    {
                        yield return child;
                    }
                }
                else
                {
                    yield return item;
                }
            }
        }
        return Group(null);
    }

    public int Resolve(TrackSample sample)
    {
        var clips = sample.Clips;
        var first = Resolve(sample.Track, clips.FirstOrDefault()?.Clip);
        return clips.Length == 2 && Resolve(sample.Track, clips[1].Clip) != first ? Resolve(sample.Track, null) : first;
    }
}
