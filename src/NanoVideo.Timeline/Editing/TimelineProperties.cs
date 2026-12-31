using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Timeline;

/// <summary>Edits tracks, attached effects, markers and local keyframes through immutable snapshots.</summary>
public static class TimelineProperties
{
    public static bool IsLocked(TimelineSequence sequence, Track track) => sequence.Hierarchy(track).Any(t => t.Locked);

    public static TimelineSequence AddTrack(TimelineSequence sequence, Track track)
    {
        if (track.Id == Guid.Empty || sequence.Tracks.Any(t => t.Id == track.Id) || string.IsNullOrWhiteSpace(track.Name))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidTrackIdentity"));
        }
        if (sequence.Hierarchy(track).Skip(1).Any(t => t.Locked))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceCannotAddToLockedGroup"));
        }
        TimelineEdit.Validate(track);
        return sequence with { Tracks = [.. sequence.Tracks, track] };
    }

    public static TimelineSequence RemoveTrack(TimelineSequence sequence, Guid id)
    {
        var track = GetTrack(sequence, id);
        if (IsLocked(sequence, track) || track.Clips.Length != 0 || track.Effects.Length != 0 || track.Components.Length != 0 ||
            sequence.Tracks.Any(t => t.ParentId == id || Instances(t).Any(e => e.BindingSources().Contains(id))))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceCannotRemoveTrack"));
        }
        return sequence with
        {
            Tracks = sequence.Tracks.Where(t => t.Id != id).ToArray(),
            Blackboard = sequence.Blackboard.WithoutOwners(new HashSet<Guid> { id })
        };
    }

    public static TimelineSequence ChangeTrack(TimelineSequence sequence, Guid id, Func<Track, Track> change)
    {
        var old = GetTrack(sequence, id);
        var edited = change(old);
        if (old == edited)
        {
            return sequence;
        }
        if (IsLocked(sequence, old) && (!old.Locked || edited != old with { Locked = false } ||
            sequence.Hierarchy(old).Skip(1).Any(t => t.Locked)))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceTrackLocked"));
        }
        if (edited.Id != old.Id || edited.Kind != old.Kind || old.ParentId != edited.ParentId ||
            string.IsNullOrWhiteSpace(edited.Name) || edited.Volume < 0 || !double.IsFinite(edited.Volume))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidTrackProperties"));
        }
        if (edited.Clips != old.Clips || edited.Transitions != old.Transitions)
        {
            TimelineEdit.Validate(edited);
        }
        if (old.InspectorOrder is { Length: > 0 } && edited.InspectorOrder == old.InspectorOrder &&
            ComponentOrder.StructureChanged(old.Effects, edited.Effects, old.Components, edited.Components))
        {
            var order = ComponentOrder.List(edited, null);
            edited = edited with { InspectorOrder = order.Length == 0 ? null : order };
        }
        return sequence with { Tracks = sequence.Tracks.Select(t => t.Id == id ? edited : t).ToArray() };
    }

    public static TimelineSequence ChangeClip(TimelineSequence sequence, Guid id, Func<Clip, Clip> change)
    {
        var track = sequence.Tracks.FirstOrDefault(t => t.Clips.Any(c => c.Id == id))
            ?? throw new InvalidOperationException(LanguageCatalog.Get("SequenceMissingClip"));
        var old = track.Clips.Single(c => c.Id == id);
        var edited = change(old);
        if (edited == old)
        {
            return sequence;
        }
        if (edited.Id != id || old.Kind != edited.Kind || old.Start != edited.Start || old.Duration != edited.Duration ||
            string.IsNullOrWhiteSpace(edited.Name) || edited.Volume < 0 || !double.IsFinite(edited.Volume) ||
            edited.FadeIn < 0 || edited.FadeOut < 0 || !double.IsFinite(edited.FadeIn + edited.FadeOut) ||
            Math.Max(edited.FadeIn, edited.FadeOut) > (edited.LocalDuration ?? edited.Duration) + 1e-8)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidClipProperties"));
        }
        if (old.InspectorOrder is { Length: > 0 } && edited.InspectorOrder == old.InspectorOrder &&
            ((old.Mask is null) != (edited.Mask is null) || old.Generator?.Id != edited.Generator?.Id ||
             ComponentOrder.StructureChanged(old.Effects, edited.Effects, old.Components, edited.Components)))
        {
            edited = edited with { InspectorOrder = ComponentOrder.List(track, edited) };
        }
        var result = ChangeTrack(sequence, track.Id, t => t with
        {
            Clips = t.Clips.Select(c => c.Id == id ? edited : c).ToArray()
        });
        ComponentLifecycle.OnValidate(sequence, edited, old.Effects, edited.Effects, result);
        return result;
    }

    public static TimelineSequence SetAlignmentMarker(TimelineSequence sequence, Guid? id)
    {
        if (id.HasValue && !sequence.Markers.Any(marker => marker.Id == id && marker.Kind == MarkerKind.Point))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidMarker"));
        }
        return sequence.AlignmentMarkerId == id ? sequence : sequence with { AlignmentMarkerId = id };
    }

    public static TimelineSequence RemoveMarker(TimelineSequence sequence, Guid id)
    {
        if (!sequence.Markers.Any(marker => marker.Id == id))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidMarker"));
        }
        if (sequence.Tracks.SelectMany(Instances).Any(effect => effect.BindingSources().Contains(id)))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceMarkerBound"));
        }
        return sequence with
        {
            Markers = sequence.Markers.Where(marker => marker.Id != id).ToArray(),
            AlignmentMarkerId = sequence.AlignmentMarkerId == id ? null : sequence.AlignmentMarkerId
        };
    }

    public static TimelineSequence SetMarker(TimelineSequence sequence, TimelineMarker marker)
    {
        if (marker.Start < 0 || !double.IsFinite(marker.Start + marker.Duration) ||
            string.IsNullOrWhiteSpace(marker.Name) || marker.Id == Guid.Empty ||
            (marker.Kind == MarkerKind.Region ? marker.Duration <= 0 : marker.Duration != 0) ||
            marker.Kind == MarkerKind.Chapter && sequence.Markers.Any(m => m.Id != marker.Id &&
                m.Kind == MarkerKind.Chapter && Math.Abs(m.Start - marker.Start) < .000001))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidMarker"));
        }
        if (sequence.Markers.Contains(marker))
        {
            return sequence;
        }
        return sequence with
        {
            Markers = sequence.Markers.Where(m => m.Id != marker.Id).Append(marker).OrderBy(m => m.Start).ToArray(),
            AlignmentMarkerId = marker.Kind != MarkerKind.Point && sequence.AlignmentMarkerId == marker.Id
                ? null : sequence.AlignmentMarkerId
        };
    }

    public static TimelineSequence ChangeEffects(TimelineSequence sequence, Guid host, Func<EffectInstance[], EffectInstance[]> change)
    {
        if (sequence.Tracks.FirstOrDefault(t => t.Id == host) is { } track)
        {
            var updated = change(track.Effects);
            var result = ChangeTrack(sequence, host, current => current with { Effects = updated });
            ComponentLifecycle.OnValidate(sequence, null, track.Effects, updated, result);
            return result;
        }
        return ChangeClip(sequence, host, c => c with { Effects = change(c.Effects) });
    }

    public static TimelineSequence ChangeEffect(TimelineSequence sequence, Guid effectId, Func<EffectInstance, EffectInstance> change)
    {
        var track = sequence.Tracks.FirstOrDefault(t => Instances(t).Any(e => e.Id == effectId))
            ?? throw new InvalidOperationException(LanguageCatalog.Get("SequenceEffectNotFound"));
        var clip = track.Clips.FirstOrDefault(c => c.Generator?.Id == effectId || c.Effects.Any(e => e.Id == effectId));
        var transition = track.Transitions.FirstOrDefault(x => x.Effect.Id == effectId);
        var original = Instances(track).Single(e => e.Id == effectId);
        var edited = change(original);
        if (edited == original)
        {
            return sequence;
        }
        if (edited.Id != effectId || edited.Start < 0 || edited.Duration <= 0 ||
            !double.IsFinite(edited.Start + (edited.Duration ?? 0)) ||
            clip is not null && (edited.Start >= clip.Duration || edited.Start + edited.Duration > clip.Duration + 1e-7))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceEffectOutsideClip"));
        }
        if (transition is not null)
        {
            return ChangeTrack(sequence, track.Id, t => t with
            {
                Transitions = t.Transitions.Select(x => x.Id == transition.Id ? x with { Effect = edited } : x).ToArray()
            });
        }
        if (clip?.Generator?.Id == effectId)
        {
            return ChangeClip(sequence, clip.Id, c => c with { Generator = edited });
        }
        return ChangeEffects(sequence, clip?.Id ?? track.Id, effects =>
            effects.Select(e => e.Id == effectId ? edited : e).ToArray());
    }

    public static TimelineSequence ReorderEffect(TimelineSequence sequence, Guid hostId, Guid id, Guid destination)
    {
        return ChangeEffects(sequence, hostId, effects =>
        {
            var from = Array.FindIndex(effects, e => e.Id == id);
            var to = Array.FindIndex(effects, e => e.Id == destination);
            if (from < 0 || to < 0 || from == to)
            {
                return effects;
            }
            if (effects[from].Stage != effects[to].Stage)
            {
                throw new InvalidOperationException(LanguageCatalog.Get("ComponentStageMismatch"));
            }
            var reordered = effects.ToList();
            reordered.RemoveAt(from);
            reordered.Insert(to, effects[from]);
            return [.. reordered];
        });
    }

    public static AnimationCurve[] SetNumericKey(AnimationCurve[] curves, string property, VideoTime time, PropertyValue value)
    {
        var curve = curves.FirstOrDefault(c => c.Property == property && c.Keys.Length > 0);
        if (!value.IsValid || !NumericLayout.For(value.Count).CanAnimate || curve is not null && value.Count != curve.Channels)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidKeyframe"));
        }
        if (curve is { IsVector: true })
        {
            var split = curve.InsertVectorKey(time);
            if (split != curve)
            {
                curves = curves.Select(c => c == curve ? split : c).ToArray();
                curve = split;
            }
        }
        var next = curve?.KeyAt(time)?.WithValue(value) ?? Keyframe.FromValue(time, value);
        return SetKey(curves, property, next.Time, next);
    }

    public static AnimationCurve[] SetKey(AnimationCurve[] curves, string property, double oldTime, Keyframe? next)
    {
        var curve = curves.FirstOrDefault(c => c.Property == property);
        if (next is not null && (next.Time < 0 || !next.IsValid ||
            curve is { Keys.Length: > 0 } && curve.Channels != next.Channels))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidKeyframe"));
        }
        // Merged legacy tracks may contain keys closer than the edit tolerance. Replace only the nearest key.
        var keys = curve?.Keys.ToList() ?? [];
        var previous = curve?.KeyAt(oldTime);
        if (previous is not null)
        {
            keys.Remove(previous);
        }
        if (next is not null)
        {
            if (previous?.Time != next.Time && keys.Any(k => Math.Abs(k.Time - next.Time) < 1e-7))
            {
                throw new InvalidOperationException(LanguageCatalog.Get("SequenceDuplicateKeyframe"));
            }
            keys.Add(next);
        }
        var rest = curves.Where(c => c.Property != property);
        return keys.Count == 0 ? [.. rest] : [.. rest, new(property, [.. keys.OrderBy(k => k.Time)])];
    }

    public static IEnumerable<EffectInstance> Instances(Track track) =>
        track.Effects.Concat(track.Clips.SelectMany(c => c.Generator is null ? c.Effects : c.Effects.Append(c.Generator)))
            .Concat(track.Transitions.Select(t => t.Effect));

    private static Track GetTrack(TimelineSequence sequence, Guid id) =>
        sequence.Tracks.SingleOrDefault(t => t.Id == id)
            ?? throw new InvalidOperationException(LanguageCatalog.Get("SequenceMissingTrack"));
}
