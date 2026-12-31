using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Maps precomposition instance time using the trim point, playback speed and child composition range.</summary>
public sealed class CompositionClock
{
    private readonly (Clip Instance, VideoTime Start)[] path;
    private readonly VideoTime start;
    private readonly VideoTime? duration;

    public CompositionClock(ProjectDocument document, Clip instance, CompositionAddress address)
    {
        var route = new List<(Clip, VideoTime)>();
        var current = CompositionGraph.Resolve(document, instance);
        route.Add((instance, current.Range.Start));
        foreach (var id in address.InstancePath)
        {
            var nested = current.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == id);
            current = CompositionGraph.Resolve(current, nested);
            route.Add((nested, current.Range.Start));
        }
        path = route.ToArray();
        Context = current;
        var owner = address.Target.ObjectId;
        foreach (var track in current.Sequence.Tracks)
        {
            var transition = track.Transitions.FirstOrDefault(t => t.Effect.Id == owner);
            var clip = track.Clips.FirstOrDefault(c => c.Id == owner || c.Id == transition?.RightId ||
                c.Generator?.Id == owner || c.Effects.Any(e => e.Id == owner));
            if (track.Id != owner && clip is null && track.Effects.All(e => e.Id != owner))
            {
                continue;
            }
            var effect = transition?.Effect ?? (clip?.Generator?.Id == owner
                ? clip.Generator : (clip?.Effects ?? track.Effects).FirstOrDefault(e => e.Id == owner));
            start = (clip?.Start ?? 0) + (effect?.Start ?? 0);
            duration = transition?.Duration ?? effect?.Duration ?? (clip?.Duration - (effect?.Start ?? 0));
            break;
        }
    }

    public ProjectDocument Context { get; }

    public VideoTime Timeline(VideoTime time)
    {
        foreach (var step in path)
        {
            time = step.Instance.SourceTime(time) + step.Start;
        }
        return time;
    }

    public VideoTime Local(VideoTime time) => Math.Clamp(Timeline(time) - start, 0, Math.Max(0, duration ?? double.MaxValue));
}
