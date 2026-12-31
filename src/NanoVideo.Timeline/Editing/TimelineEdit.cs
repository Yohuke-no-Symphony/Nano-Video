using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

/// <summary>Every editing command produces a new snapshot so undo can safely reuse the original arrays.</summary>
public static partial class TimelineEdit
{
    private const double EPSILON = 1e-8;

    public static TimelineSequence SetTransition(TimelineSequence sequence, Guid leftId, Guid rightId,
        VideoTime duration, EffectInstance effect, bool ripple = false)
    {
        var track = Find(sequence, leftId);
        var clips = Ordered(track);
        var i = Array.FindIndex(clips, c => c.Id == leftId);
        if (track.Kind != TrackKind.Standard || i + 1 >= clips.Length || clips[i + 1].Id != rightId ||
            !clips[i].HasPicture || !clips[i + 1].HasPicture ||
            !double.IsFinite(duration) || duration < 0)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceTransitionNeedsVisuals"));
        }
        var existing = track.Transitions.FirstOrDefault(t => t.LeftId == leftId && t.RightId == rightId);
        var previous = existing?.Duration ?? 0;
        if (Math.Abs(clips[i].End - clips[i + 1].Start - previous) > EPSILON)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceGapAtCut"));
        }
        var transitions = track.Transitions.Where(t => t != existing).ToList();
        if (duration > 0)
        {
            transitions.Add(new(existing?.Id ?? Guid.NewGuid(), leftId, rightId, duration, effect));
        }
        for (var j = i + 1; j < clips.Length && (ripple || j == i + 1); j++)
        {
            clips[j] = clips[j] with { Start = clips[j].Start + previous - duration };
        }
        var edited = Commit(sequence, track with { Clips = clips, Transitions = transitions.ToArray() });
        return existing is null || duration > 0 && existing.Effect.Id == effect.Id
            ? edited : ProtectSources(sequence, edited);
    }

    public static TimelineSequence Insert(TimelineSequence sequence, Guid trackId, Clip clip,
        bool ripple = false, bool overwrite = false) => InsertRange(sequence, trackId, [clip], ripple, overwrite);

    /// <summary>Inserts a batch of clips from one snapshot. Merges adjacent overwrite ranges before processing existing transitions.</summary>
    public static TimelineSequence InsertRange(TimelineSequence sequence, Guid trackId, IReadOnlyList<Clip> clips,
        bool ripple = false, bool overwrite = false)
    {
        var ids = clips.Select(c => c.Id).ToHashSet();
        if (ids.Count != clips.Count || ids.Contains(Guid.Empty) || sequence.Tracks.Any(t => t.Clips.Any(c => ids.Contains(c.Id))))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceDuplicateClipId"));
        }
        return Place(sequence, clips.Select(clip => (trackId, clip)), [], ripple, overwrite);
    }

    public static TimelineSequence Delete(TimelineSequence sequence, IEnumerable<Guid> ids, bool ripple = false)
    {
        var removed = ids.ToHashSet();
        return ProtectSources(sequence, ClipBindings.Remove(RemoveClips(sequence, removed, ripple), removed));
    }

    private static TimelineSequence RemoveClips(TimelineSequence sequence, HashSet<Guid> removed, bool ripple)
    {
        foreach (var track in sequence.Tracks.Where(t => t.Clips.Any(c => removed.Contains(c.Id))))
        {
            var retained = new List<Clip>();
            VideoTime shift = 0;
            foreach (var c in Ordered(track))
            {
                if (removed.Contains(c.Id))
                {
                    shift += c.Duration - track.Transitions.Where(t => t.RightId == c.Id ||
                        t.LeftId == c.Id && !removed.Contains(t.RightId)).Sum(t => t.Duration);
                    continue;
                }
                retained.Add(ripple ? c with { Start = c.Start - shift } : c);
            }
            sequence = Commit(sequence, track with
            {
                Clips = retained.ToArray(),
                Transitions = track.Transitions.Where(t => !removed.Contains(t.LeftId) && !removed.Contains(t.RightId)).ToArray()
            });
        }
        return sequence;
    }

    public static TimelineSequence Move(TimelineSequence sequence, Guid clipId, Guid targetTrackId, VideoTime start,
        bool ripple = false, bool overwrite = false)
    {
        var source = Find(sequence, clipId);
        var clip = source.Clips.Single(c => c.Id == clipId);
        if (source.Id == targetTrackId && Math.Abs(clip.Start - start) < EPSILON)
        {
            return sequence;
        }
        var deleted = RemoveClips(sequence, [clipId], ripple);
        return Place(deleted, [(targetTrackId, clip with { Start = start })], [], ripple, overwrite, sequence);
    }

    public static TimelineSequence Resize(TimelineSequence sequence, Guid clipId, VideoTime start, VideoTime duration,
        bool stretch = false, bool ripple = false, bool overwrite = false)
    {
        CheckMode(ripple, overwrite);
        var track = Find(sequence, clipId);
        var clips = Ordered(track);
        var i = Array.FindIndex(clips, c => c.Id == clipId);
        var old = clips[i];
        clips[i] = Retime(old, start, duration, stretch);
        if (overwrite && (start < old.Start - EPSILON || clips[i].End > old.End + EPSILON))
        {
            var ranges = new List<(VideoTime Start, VideoTime End)>();
            if (start < old.Start - EPSILON)
            {
                ranges.Add((start, old.Start));
            }
            if (clips[i].End > old.End + EPSILON)
            {
                ranges.Add((old.End, clips[i].End));
            }
            var splits = new List<ClipFragment>();
            var removed = new HashSet<Guid>();
            var edited = Slice(track, ranges, splits, removed);
            var updated = edited.Clips.Select(c => c.Id == clipId ? clips[i] : c).OrderBy(c => c.Start).ToArray();
            return ProtectSources(sequence, UpdateBindings(Commit(sequence, edited with { Clips = updated }), splits, removed));
        }
        var delta = clips[i].End - old.End;
        for (var j = i + 1; j < clips.Length && ripple; j++)
        {
            clips[j] = clips[j] with { Start = clips[j].Start + delta };
        }
        var resized = Commit(sequence, track with { Clips = clips });
        return clips[i].Effects.Length == old.Effects.Length ? resized : ProtectSources(sequence, resized);
    }

    public static TimelineSequence Roll(TimelineSequence sequence, Guid leftId, Guid rightId, VideoTime delta)
    {
        var track = Find(sequence, leftId);
        var clips = Ordered(track);
        var i = Array.FindIndex(clips, c => c.Id == leftId);
        if (i + 1 >= clips.Length || clips[i + 1].Id != rightId || clips[i].End < clips[i + 1].Start - EPSILON)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceDragSharedBoundary"));
        }
        var left = clips[i];
        var right = clips[i + 1];
        clips[i] = Retime(left, left.Start, left.Duration + delta, false);
        clips[i + 1] = Retime(right, right.Start + delta, right.Duration - delta, false);
        var rolled = Commit(sequence, track with { Clips = clips });
        return clips[i + 1].Effects.Length == right.Effects.Length && clips[i].Effects.Length == left.Effects.Length
            ? rolled : ProtectSources(sequence, rolled);
    }

    public static TimelineSequence Paste(TimelineSequence sequence, Guid targetTrackId, IEnumerable<Clip> clips,
        VideoTime start, bool ripple = false, bool overwrite = false) => Paste(sequence, [(targetTrackId, clips.ToArray())],
            sequence.Tracks.SelectMany(t => t.Transitions), start, ripple, overwrite);

    /// <summary>Pastes clips spanning multiple tracks and their internal transitions in one operation. Preserves timing offsets and remaps references between clips.</summary>
    public static TimelineSequence Paste(TimelineSequence sequence, IEnumerable<(Guid TrackId, Clip[] Clips)> rows,
        IEnumerable<Transition> transitions, VideoTime start, bool ripple = false, bool overwrite = false) =>
        Paste(sequence, rows, transitions, start, out _, ripple, overwrite);

    public static TimelineSequence Paste(TimelineSequence sequence, IEnumerable<(Guid TrackId, Clip[] Clips)> rows,
        IEnumerable<Transition> transitions, VideoTime start, out Guid[] created, bool ripple = false, bool overwrite = false,
        TimelineBlackboard? clipboard = null)
    {
        var items = rows.SelectMany(row => row.Clips.Select(clip => (row.TrackId, Clip: clip))).ToArray();
        var ids = items.ToDictionary(item => item.Clip.Id, _ => Guid.NewGuid());
        created = items.Select(item => ids[item.Clip.Id]).ToArray();
        if (items.Length == 0)
        {
            return sequence;
        }
        var selectedCuts = transitions.Where(t => ids.ContainsKey(t.LeftId) && ids.ContainsKey(t.RightId)).ToArray();
        var objects = new Dictionary<Guid, Guid>(ids);
        foreach (var (_, clip) in items)
        {
            foreach (var component in clip.Components)
            {
                objects.Add(component.Id, Guid.NewGuid());
            }
            if (clip.Generator is { } generator)
            {
                objects.Add(generator.Id, Guid.NewGuid());
            }
            foreach (var saved in clip.SuspendedGenerators ?? [])
            {
                objects.Add(saved.Id, Guid.NewGuid());
            }
            foreach (var effect in clip.Effects)
            {
                objects.Add(effect.Id, Guid.NewGuid());
            }
        }
        foreach (var cut in selectedCuts)
        {
            objects.Add(cut.Effect.Id, Guid.NewGuid());
        }
        if (clipboard is not null)
        {
            var suspended = items.SelectMany(item => item.Clip.SuspendedOverrides ?? [])
                .Select(item => item.ParentVariableId).OfType<Guid>();
            var parameters = items.SelectMany(item => RigInputs(item.Clip))
                .Where(p => p.Source == RigParameterSource.Blackboard).Select(p => p.SourceId);
            sequence = PasteVariables(sequence, clipboard, objects, suspended.Concat(parameters));
        }
        var delta = start - items.Min(item => item.Clip.Start);
        var links = items.SelectMany(item => new[] { item.Clip.StyleLink, item.Clip.AnimationLink, item.Clip.EffectsLink })
            .OfType<Guid>().GroupBy(id => id).Where(group => group.Count() > 1)
            .ToDictionary(group => group.Key, _ => Guid.NewGuid());
        Guid? Link(Guid? id) => id is { } link && links.TryGetValue(link, out var copy) ? copy : null;
        static AnimationCurve[] Curves(AnimationCurve[] curves) =>
            curves.Select(curve => curve with { Keys = [.. curve.Keys] }).ToArray();

        EffectInstance Clone(EffectInstance effect) => ClipBindings.Remap(effect, ids) with
        {
            Id = objects[effect.Id], Parameters = new(effect.Parameters), VectorParameters = new(effect.VectorParameters),
            Drivers = PropertyDriver.Remap(effect.Drivers, objects),
            Bakes = PropertyBake.Copy(effect.Bakes),
            Curves = Curves(effect.Curves)
        };
        var copies = items.Select(item => (item.TrackId, Clip: item.Clip with
        {
            Id = ids[item.Clip.Id], Start = item.Clip.Start + delta,
            InspectorOrder = ComponentOrderKey.Remap(item.Clip.InspectorOrder, objects),
            Components = item.Clip.Components.Select(component => component.Copy(id => objects.GetValueOrDefault(id, id))).ToArray(),
            StyleLink = Link(item.Clip.StyleLink), AnimationLink = Link(item.Clip.AnimationLink),
            EffectsLink = Link(item.Clip.EffectsLink), TextOverrides = new(item.Clip.TextOverrides),
            ImageOverrides = new(item.Clip.ImageOverrides), BlackboardInputs = new(item.Clip.BlackboardInputs),
            PropertyOverrides = item.Clip.PropertyOverrides.Select(p => p.Copy()).ToArray(),
            SuspendedOverrides = item.Clip.SuspendedOverrides?.Select(p => p with
            {
                Edit = p.Edit.Copy(objects),
                ParentVariableId = p.ParentVariableId is { } parent ? objects.GetValueOrDefault(parent, parent) : null
            }).ToArray(),
            Shape = item.Clip.Shape is { } shape ? shape with { Points = [.. shape.Points] } : null,
            Mask = item.Clip.Mask is { } mask ? mask with { Points = [.. mask.Points] } : null,
            Generator = item.Clip.Generator is null ? null : Clone(item.Clip.Generator),
            SuspendedGenerators = item.Clip.SuspendedGenerators?.Select(Clone).ToArray(),
            Rig = item.Clip.Rig?.Remap(id => objects.GetValueOrDefault(id, id)),
            SuspendedRigs = item.Clip.SuspendedRigs?.Select(r => r with
            {
                Instance = r.Instance.Remap(id => objects.GetValueOrDefault(id, id)), Curves = Curves(r.Curves),
                Drivers = PropertyDriver.Remap(r.Drivers, objects), Bakes = PropertyBake.Copy(r.Bakes)
            }).ToArray(),
            Drivers = PropertyDriver.Remap(item.Clip.Drivers, objects),
            Bakes = PropertyBake.Copy(item.Clip.Bakes),
            Effects = item.Clip.Effects.Select(Clone).ToArray(), Curves = Curves(item.Clip.Curves)
        }));
        var cuts = selectedCuts.Select(cut => cut with
        {
            Id = Guid.NewGuid(), LeftId = ids[cut.LeftId], RightId = ids[cut.RightId], Effect = Clone(cut.Effect)
        });
        var pasted = Place(sequence, copies, cuts, ripple, overwrite);
        return CopyBlackboardBindings(pasted, objects, clipboard ?? sequence.Blackboard);
    }

    private static TimelineSequence PasteVariables(TimelineSequence sequence, TimelineBlackboard clipboard,
        Dictionary<Guid, Guid> objects, IEnumerable<Guid> suspended)
    {
        var board = sequence.Blackboard;
        var used = clipboard.Bindings.Where(b => objects.ContainsKey(b.Address.InstancePath.FirstOrDefault(b.Address.Target.ObjectId)))
            .Select(b => b.VariableId).Concat(suspended).ToHashSet();
        used.ExceptWith(board.Variables.Select(v => v.Id));
        if (used.Count == 0)
        {
            return sequence;
        }
        // Never attach to an unrelated variable just because another timeline uses the same name.
        var names = board.Variables.Select(v => v.Name.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var variables = board.Variables.ToList();
        foreach (var variable in clipboard.Variables.Where(v => used.Contains(v.Id)))
        {
            var name = variable.Name;
            for (var suffix = 2; !names.Add(name.Trim()); suffix++)
            {
                name = $"{variable.Name} {suffix}";
            }
            var copy = variable with { Id = Guid.NewGuid(), Name = name, Choices = [.. variable.Choices] };
            objects.Add(variable.Id, copy.Id);
            variables.Add(copy);
        }
        return sequence with { Blackboard = board with { Variables = [.. variables] } };
    }

    private static TimelineSequence CopyBlackboardBindings(TimelineSequence sequence, IReadOnlyDictionary<Guid, Guid> objects,
        TimelineBlackboard? original = null)
    {
        var board = sequence.Blackboard;
        var copied = (original ?? board).Bindings.Where(b =>
        {
            var id = b.Address.InstancePath.FirstOrDefault(b.Address.Target.ObjectId);
            return objects.TryGetValue(id, out var copy) && copy != id;
        }).Select(b => b with
        {
            Address = b.Address.Copy(objects), VariableId = objects.GetValueOrDefault(b.VariableId, b.VariableId)
        }).ToArray();
        return copied.Length == 0 ? sequence : sequence with
        {
            Blackboard = board with { Bindings = [.. board.Bindings, .. copied] }
        };
    }

    /// <summary>Matches destination tracks by clip ID and preserves internal transitions, effect instances and their references when moving a group.</summary>
    public static TimelineSequence Move(TimelineSequence sequence, IReadOnlyDictionary<Guid, Guid> destinations,
        VideoTime delta, bool ripple = false, bool overwrite = false)
    {
        if (destinations.Count == 0)
        {
            return sequence;
        }
        var items = sequence.Tracks.SelectMany(track => track.Clips
            .Where(c => destinations.ContainsKey(c.Id)).Select(clip => (Source: track.Id, Clip: clip))).ToArray();
        if (items.Length != destinations.Count)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceMissingClip"));
        }
        if (Math.Abs(delta) < EPSILON && items.All(item => destinations[item.Clip.Id] == item.Source))
        {
            return sequence;
        }
        var cuts = sequence.Tracks.SelectMany(t => t.Transitions)
            .Where(t => destinations.ContainsKey(t.LeftId) && destinations.ContainsKey(t.RightId));
        var moved = items.Select(item => (destinations[item.Clip.Id], item.Clip with { Start = item.Clip.Start + delta }));
        return Place(RemoveClips(sequence, destinations.Keys.ToHashSet(), ripple), moved, cuts, ripple, overwrite, sequence);
    }

    private static TimelineSequence Place(TimelineSequence sequence, IEnumerable<(Guid TrackId, Clip Clip)> incoming,
        IEnumerable<Transition> transitions, bool ripple, bool overwrite, TimelineSequence? beforeMove = null)
    {
        CheckMode(ripple, overwrite);
        var original = beforeMove ?? sequence;
        var cuts = transitions.ToDictionary(t => t.RightId);
        var removed = new HashSet<Guid>();
        var splits = new List<ClipFragment>();
        foreach (var row in incoming.GroupBy(item => item.TrackId))
        {
            var track = Get(sequence, row.Key);
            var clips = row.Select(item => item.Clip).OrderBy(c => c.Start).ToArray();
            var internalCuts = clips.Where(c => cuts.ContainsKey(c.Id)).Select(c => cuts[c.Id]);
            if (overwrite)
            {
                track = Slice(track, CoveredRanges(clips), splits, removed);
            }
            var retained = Ordered(track);
            if (ripple)
            {
                var cursor = 0;
                var shift = 0d;
                for (var i = 0; i < retained.Length; i++)
                {
                    while (cursor < clips.Length && clips[cursor].Start <= retained[i].Start + shift + EPSILON)
                    {
                        var next = clips[cursor++];
                        shift += next.Duration - (cuts.GetValueOrDefault(next.Id)?.Duration ?? 0);
                    }
                    retained[i] = retained[i] with { Start = retained[i].Start + shift };
                }
            }
            sequence = Commit(sequence, track with
            {
                Clips = retained.Concat(clips).OrderBy(c => c.Start).ToArray(),
                Transitions = [.. track.Transitions, .. internalCuts]
            });
        }
        var result = UpdateBindings(sequence, splits, removed);
        // A move without overwriting can drop only transitions to unselected clips. Transitions inside the group follow it to the destination track.
        var lostCut = beforeMove is not null && original.Tracks.Sum(t => t.Transitions.Length) >
            result.Tracks.Sum(t => t.Transitions.Length);
        return overwrite || lostCut ? ProtectSources(original, result) : result;
    }

    public static TimelineSequence MoveTrack(TimelineSequence sequence, Guid trackId, Guid? parentId, int index)
    {
        var source = Get(sequence, trackId);
        var moved = source with { ParentId = parentId };
        if (parentId is { } parent && (Get(sequence, parent).Kind != TrackKind.Group ||
            sequence.Hierarchy(Get(sequence, parent)).Any(p => p.Id == trackId || p.Locked)))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidTrackMove"));
        }
        if (TimelineProperties.IsLocked(sequence, source))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceLockedTrack"));
        }
        var list = sequence.Tracks.Where(t => t.Id != trackId).ToList();
        var siblings = list.Where(t => t.ParentId == parentId).ToArray();
        var at = Math.Clamp(index, 0, siblings.Length);
        list.Insert(at == siblings.Length ? list.Count : list.IndexOf(siblings[at]), moved);
        return sequence with { Tracks = list.ToArray() };
    }

    private static Clip Retime(Clip clip, VideoTime start, VideoTime duration, bool stretch)
    {
        if (duration <= 0 || !double.IsFinite(duration + start))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidDuration"));
        }
        var factor = stretch ? duration / clip.Duration : 1;
        var trim = stretch ? 0 : start - clip.Start;
        var bound = clip.Kind is ClipKind.Video or ClipKind.Audio or ClipKind.Midi or ClipKind.Composition or ClipKind.Rig;
        var offset = (clip.LocalOffset + trim) * factor;
        var length = Math.Max((clip.LocalDuration ?? clip.Duration) * factor, offset + duration);
        AnimationCurve[] Curves(AnimationCurve[] curves, VideoTime shift) =>
            curves.Select(curve => curve with
            {
                Keys = curve.Keys.Select(k => k with
                {
                    Time = (k.Time - shift) * factor, InTangent = k.InTangent / factor, OutTangent = k.OutTangent / factor,
                    InTangentY = k.InTangentY / factor, OutTangentY = k.OutTangentY / factor,
                    InTangentZ = k.InTangentZ / factor, OutTangentZ = k.OutTangentZ / factor
                }).ToArray()
            }).ToArray();
        EffectInstance Adjust(EffectInstance e)
        {
            if (e.Role is EffectRole.Entrance or EffectRole.Exit)
            {
                return e with
                {
                    Start = 0, Duration = Math.Min(duration, (e.Duration ?? .5) * factor),
                    Curves = Curves(e.Curves, 0), Drivers = RetimeDrivers(e.Drivers, 0, factor),
                    Bakes = PropertyBake.Copy(e.Bakes, factor: factor)
                };
            }
            var from = (e.Start - trim) * factor;
            var end = from + (e.Duration ?? clip.Duration - e.Start) * factor;
            var shift = Math.Max(0, -from / factor);
            var keepPhase = e.Role is EffectRole.VisualEffect or EffectRole.PositionMotion or EffectRole.TextMotion or
                EffectRole.ScriptMachine or EffectRole.PropertyGraph;
            if (keepPhase && e.SimulationOffset > 0 && from > 0)
            {
                // When restoring a trimmed section on the left, restore preroll and keyframe times before moving the emission start.
                var restored = Math.Min(e.SimulationOffset, from / factor);
                from -= restored * factor;
                shift -= restored;
            }
            return e with
            {
                Start = Math.Max(0, from),
                SimulationOffset = keepPhase
                    ? (e.SimulationOffset + shift) * factor : e.SimulationOffset,
                Duration = e.Duration.HasValue ? Math.Min(end, duration) - Math.Max(0, from) : null,
                Curves = Curves(e.Curves, shift), Drivers = RetimeDrivers(e.Drivers, shift, factor),
                Bakes = PropertyBake.Copy(e.Bakes, shift: shift, factor: factor)
            };
        }
        return clip with
        {
            Start = start, Duration = duration, SourceIn = bound ? clip.SourceIn + trim * clip.Speed : clip.SourceIn,
            ExtendSource = clip.ExtendSource && clip.SourceIn + (trim + duration / factor) * clip.Speed > clip.SourceDuration,
            Speed = clip.Speed / factor, Curves = Curves(clip.Curves, trim),
            Components = clip.Components.Select(component => component with
            {
                Curves = Curves(component.Curves, trim)
            }).ToArray(),
            Drivers = RetimeDrivers(clip.Drivers, trim, factor),
            Bakes = PropertyBake.Copy(clip.Bakes, shift: trim, factor: factor),
            Effects = clip.Effects.Select(Adjust).Where(e => e.Start < duration && e.Duration is null or { TotalSeconds: > 0 }).ToArray(),
            Generator = clip.Generator is null ? null : Adjust(clip.Generator),
            SuspendedGenerators = clip.SuspendedGenerators?.Select(Adjust).ToArray(),
            SuspendedRigs = clip.SuspendedRigs?.Select(r => r with
            {
                SourceIn = Math.Max(0, r.SourceIn + trim * r.Speed), Speed = r.Speed / factor,
                Curves = Curves(r.Curves, trim), Drivers = RetimeDrivers(r.Drivers, trim, factor),
                Bakes = PropertyBake.Copy(r.Bakes, shift: trim, factor: factor)
            }).ToArray(),
            LocalOffset = Math.Max(0, offset), LocalDuration = Math.Max(duration, length),
            FadeIn = clip.FadeIn * factor, FadeOut = clip.FadeOut * factor
        };
    }

    private static Track Get(TimelineSequence sequence, Guid id) =>
        Array.Find(sequence.Tracks, t => t.Id == id)
            ?? throw new InvalidOperationException(LanguageCatalog.Get("SequenceMissingTrack"));

    private static Track Find(TimelineSequence sequence, Guid id) =>
        Array.Find(sequence.Tracks, t => t.Clips.Any(c => c.Id == id))
            ?? throw new InvalidOperationException(LanguageCatalog.Get("SequenceMissingClip"));

    private static Clip[] Ordered(Track t) => t.Clips.OrderBy(c => c.Start).ToArray();

    private static TimelineSequence Commit(TimelineSequence sequence, Track track) =>
        TimelineProperties.ChangeTrack(sequence, track.Id, _ => track);

    internal static void Validate(Track track)
    {
        var remaining = track.Transitions.ToDictionary(t => t.RightId);
        var clips = track.Clips;
        for (var i = 0; i < clips.Length; i++)
        {
            var c = clips[i];
            if (c.Text is { } text && !TextTiming.Valid(text))
            {
                throw new InvalidOperationException(LanguageCatalog.Get("TextTimingConflict"));
            }
            if (track.Kind != TrackKind.Standard || !double.IsFinite(c.End + c.SourceIn + c.Speed + c.LocalOffset) ||
                c.Start < -EPSILON || c.Duration <= 0 || c.Speed <= 0 || c.SourceIn < -EPSILON ||
                c.LocalOffset < -EPSILON || c.LocalDuration is { } local &&
                (!double.IsFinite(local) || c.LocalOffset + c.Duration > local + EPSILON) ||
                c.ExtendSource && (c.SourceDuration is not { TotalSeconds: > 0 } ||
                    c.Kind is not (ClipKind.Video or ClipKind.Audio or ClipKind.Midi or ClipKind.Composition)) ||
                c.SourceDuration is { } length && (!double.IsFinite(length) || !c.ExtendSource && c.SourceTime(c.End) > length + EPSILON))
            {
                throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidClipTarget"));
            }
            if (i == 0)
            {
                continue;
            }
            var prior = clips[i - 1];
            var overlap = prior.End - c.Start;
            if (remaining.Remove(c.Id, out var cut))
            {
                if (!prior.HasPicture || !c.HasPicture || prior.Id != cut.LeftId ||
                    Math.Abs(overlap - cut.Duration) > EPSILON || !double.IsFinite(cut.Duration) || cut.Duration <= 0 ||
                    cut.Duration > Math.Min(c.Duration, prior.Duration) + EPSILON ||
                    i >= 2 && clips[i - 2].End - c.Start > EPSILON)
                {
                    throw new InvalidOperationException(LanguageCatalog.Get("SequenceTransitionTooLong"));
                }
            }
            else if (overlap > EPSILON)
            {
                throw new InvalidOperationException(LanguageCatalog.Get("SequenceClipOverlap"));
            }
        }
        if (remaining.Count > 0)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceTransitionAdjacency"));
        }
    }
}
