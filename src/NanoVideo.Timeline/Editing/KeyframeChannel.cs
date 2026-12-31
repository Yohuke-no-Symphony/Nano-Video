using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

internal sealed record KeyframeChannel(Track Track, Clip? Clip, EffectInstance? Effect, VideoTime Start, VideoTime Duration)
{
    internal AnimationCurve[] Curves => Effect?.Curves ?? Clip?.Curves ?? Track.Curves;

    internal TimelineSequence Replace(TimelineSequence sequence, AnimationCurve[] curves)
    {
        if (Effect is not null)
        {
            return TimelineProperties.ChangeEffect(sequence, Effect.Id, effect => effect with { Curves = curves });
        }
        return Clip is not null
            ? TimelineProperties.ChangeClip(sequence, Clip.Id, clip => clip with { Curves = curves })
            : TimelineProperties.ChangeTrack(sequence, Track.Id, track => track with { Curves = curves });
    }

    internal static Dictionary<Guid, KeyframeChannel> Index(TimelineSequence sequence, VideoTime end,
        IEnumerable<Guid> targets)
    {
        var ids = targets.ToHashSet();
        var result = new Dictionary<Guid, KeyframeChannel>();
        foreach (var track in sequence.Tracks)
        {
            void Add(Clip? clip, EffectInstance? effect, double? transition = null)
            {
                var id = effect?.Id ?? clip?.Id ?? track.Id;
                if (!ids.Contains(id))
                {
                    return;
                }
                var offset = effect?.Start ?? 0;
                var start = (clip?.Start ?? 0) + offset;
                var duration = transition ?? effect?.Duration ?? (clip?.Duration ?? end) - offset;
                result.Add(id, new(track, clip, effect, start, duration));
            }

            Add(null, null);
            foreach (var effect in track.Effects)
            {
                Add(null, effect);
            }
            foreach (var clip in track.Clips)
            {
                Add(clip, null);
                if (clip.Generator is { } generator)
                {
                    Add(clip, generator);
                }
                foreach (var effect in clip.Effects)
                {
                    Add(clip, effect);
                }
            }
            foreach (var transition in track.Transitions.Where(cut => ids.Contains(cut.Effect.Id)))
            {
                Add(track.Clips.Single(c => c.Id == transition.RightId), transition.Effect, transition.Duration);
            }
        }
        return result;
    }
}
