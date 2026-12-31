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

        void Visit(ProjectDocument owner, double offset, double speed, double begin, double end, Guid? parent,
            Dictionary<CompositionAddress, AnimationCurve[]> bindings)
        {
            AnimationCurve[] Volume(Guid id, AnimationCurve[] curves, double origin, double start = 0)
            {
                if (bindings.Count > 0 && bindings.TryGetValue(new(new(id, nameof(Clip.Volume))), out var input))
                {
                    // Bus curves use the master clock. MixVoice reads a trimmed voice relative to its audible start.
                    return start == 0 ? input : Map(input, -start, 1);
                }
                return Map(curves.Where(c => c.Property == nameof(Clip.Volume)), origin - start, speed);
            }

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
                    group = Gain(group, source.Name, source.Volume, Volume(source.Id, source.Curves, offset));
                }
                var voices = new List<Clip>();
                foreach (var clip in audible)
                {
                    var start = Math.Max(begin, clip.Start);
                    var stop = Math.Min(end, clip.End);
                    var local = start - clip.Start;
                    var at = offset + start / speed;
                    var duration = (stop - start) / speed;
                    var origin = offset + clip.Start / speed;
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
                        var gain = Gain(group, clip.Name, clip.Volume, Volume(clip.Id, clip.Curves, origin));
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
                        var inputs = BindInputs(clip, child.Sequence.Blackboard, bindings, origin, speed);
                        Visit(child, at - from / mappedSpeed, mappedSpeed, from, to, gain, inputs);
                    }
                    else
                    {
                        voices.Add(clip with
                        {
                            Id = Guid.NewGuid(), Start = at, Duration = duration, Speed = mappedSpeed,
                            SourceIn = clip.SourceTime(start), LocalOffset = (clip.LocalOffset + local) / speed,
                            LocalDuration = (clip.LocalDuration ?? clip.Duration) / speed,
                            FadeIn = clip.FadeIn / speed, FadeOut = clip.FadeOut / speed,
                            Curves = Volume(clip.Id, clip.Curves, origin, at)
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
        Visit(document, 0, 1, 0, double.PositiveInfinity, null, []);
        return document with { Sequence = document.Sequence with { Tracks = [.. tracks] } };
    }

    private static Dictionary<CompositionAddress, AnimationCurve[]> BindInputs(Clip clip, TimelineBlackboard board,
        Dictionary<CompositionAddress, AnimationCurve[]> parent, double origin, double speed)
    {
        // Project each input to master time once at its authoring instance, then forward it unchanged.
        var result = new Dictionary<CompositionAddress, AnimationCurve[]>();
        foreach (var (address, curves) in parent)
        {
            if (address.InstancePath.Length > 0 && address.InstancePath[0] == clip.Id)
            {
                result[address with { InstancePath = address.InstancePath[1..] }] = curves;
            }
        }
        foreach (var binding in board.Bindings)
        {
            var address = binding.Address;
            var property = address.Target.Property;
            if (property != nameof(Clip.Volume) && !TimelineBlackboard.TryGetId(property, out _))
            {
                continue;
            }
            // A local binding supersedes a direct override from an ancestor, even for a constant value.
            result.Remove(address);
            if (!board.Variables.Any(v => v.Id == binding.VariableId && v.IsPublic && v.Kind == BlackboardKind.Number))
            {
                continue;
            }
            var key = TimelineBlackboard.Key(binding.VariableId);
            if (!parent.TryGetValue(new(new(clip.Id, key)), out var curves))
            {
                curves = Map(clip.Curves.Where(c => c.Property == key && c.Channels == 1), origin, speed);
            }
            if (curves.Length > 0)
            {
                result[address] = curves;
            }
        }
        return result;
    }

    private static AnimationCurve[] Map(IEnumerable<AnimationCurve> curves, double offset, double speed) =>
        curves.Select(curve => curve with
        {
            Property = nameof(Clip.Volume),
            RuntimeInterval = curve.RuntimeInterval is { } interval
                ? new(offset + interval.In / speed, offset + interval.Out / speed) : null,
            Keys = curve.Keys.Select(key => key with
            {
                Time = offset + key.Time / speed, InTangent = key.InTangent * speed, OutTangent = key.OutTangent * speed
            }).ToArray()
        }).ToArray();
}
