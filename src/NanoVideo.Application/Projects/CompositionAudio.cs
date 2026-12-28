using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal static class CompositionAudio
{
    internal static ProjectDocument Flatten(ProjectDocument document)
    {
        var tracks = new List<Track>();
        Guid? Gain(Guid? parent, string name, double volume, AnimationCurve[] curves)
        {
            if (volume == 1 && curves.Length == 0)
            {
                return parent;
            }
            var group = new Track(Guid.NewGuid(), name, TrackKind.Group)
            {
                ParentId = parent, Volume = volume, Curves = curves
            };
            tracks.Add(group);
            return group.Id;
        }

        void Visit(ProjectDocument owner, double offset, double speed, double begin, double end, Guid? parent)
        {
            foreach (var track in owner.Sequence.AudibleTracks())
            {
                var audible = track.Clips.Where(c => c.HasSound && !c.Muted && c.End > begin && c.Start < end).ToArray();
                if (audible.Length == 0)
                {
                    continue;
                }
                var group = parent;
                foreach (var source in owner.Sequence.Hierarchy(track).Reverse())
                {
                    group = Gain(group, source.Name, source.Volume, MapVolume(source.Curves, offset, speed));
                }
                var voices = new List<Clip>();
                foreach (var clip in audible)
                {
                    var start = Math.Max(begin, clip.Start);
                    var stop = Math.Min(end, clip.End);
                    var local = start - clip.Start;
                    var at = offset + start / speed;
                    var duration = (stop - start) / speed;
                    var mappedSpeed = speed * clip.Speed;
                    if (clip.Kind == ClipKind.Composition)
                    {
                        var child = CompositionGraph.Resolve(owner, clip);
                        var from = child.Range.Start + clip.SourceTime(start);
                        var to = Math.Min(child.Range.End ?? double.PositiveInfinity, from + duration * mappedSpeed);
                        if (to <= from)
                        {
                            continue;
                        }
                        var origin = offset + clip.Start / speed;
                        var gain = Gain(group, clip.Name, clip.Volume, MapVolume(clip.Curves, origin, speed));
                        var head = origin - clip.LocalOffset / speed;
                        if (clip.FadeIn > 0)
                        {
                            gain = Gain(gain, clip.Name, 1,
                                [new(nameof(Track.Volume), [new(head, 0), new(head + clip.FadeIn / speed, 1)])]);
                        }
                        if (clip.FadeOut > 0)
                        {
                            var tail = head + (clip.LocalDuration ?? clip.Duration) / speed;
                            gain = Gain(gain, clip.Name, 1,
                                [new(nameof(Track.Volume), [new(tail - clip.FadeOut / speed, 1), new(tail, 0)])]);
                        }
                        Visit(child, at - from / mappedSpeed, mappedSpeed, from, to, gain);
                    }
                    else
                    {
                        voices.Add(clip with
                        {
                            Id = Guid.NewGuid(), Start = at, Duration = duration, Speed = mappedSpeed,
                            SourceIn = clip.SourceTime(start), LocalOffset = (clip.LocalOffset + local) / speed,
                            LocalDuration = (clip.LocalDuration ?? clip.Duration) / speed,
                            FadeIn = clip.FadeIn / speed, FadeOut = clip.FadeOut / speed,
                            Curves = MapVolume(clip.Curves, -local / speed, speed)
                        });
                    }
                }
                if (voices.Count != 0)
                {
                    tracks.Add(new(Guid.NewGuid(), track.Name, TrackKind.Standard)
                    {
                        ParentId = group, Clips = [.. voices]
                    });
                }
            }
        }
        Visit(document, 0, 1, 0, double.PositiveInfinity, null);
        return document with { Sequence = document.Sequence with { Tracks = [.. tracks] } };
    }

    private static AnimationCurve[] MapVolume(AnimationCurve[] curves, double offset, double speed) =>
        curves.Where(c => c.Property == nameof(Clip.Volume)).Select(curve => curve with
        {
            Keys = curve.Keys.Select(key => key with
            {
                Time = offset + key.Time / speed, InTangent = key.InTangent * speed, OutTangent = key.OutTangent * speed
            }).ToArray()
        }).ToArray();
}
