using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Synchronizes styles, keyframes or effects through independent link IDs while keeping text, media references and timing separate.</summary>
public static class ClipLinks
{
    /// <summary>Returns resource IDs for a clip in the specified link scope.</summary>
    public static Guid? Id(Clip clip, ClipLinkKind kind) => kind switch
    {
        ClipLinkKind.Style => clip.StyleLink,
        ClipLinkKind.Animation => clip.AnimationLink,
        ClipLinkKind.Effects => clip.EffectsLink,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    /// <summary>Establishes a two-way link from current source properties and preserves the target clip's timeline identity.</summary>
    public static ProjectDocument Connect(ProjectDocument document, Guid targetId, Guid sourceId, ClipLinkKind kind,
        bool keepCopiedDrivers = false)
    {
        var clips = ProjectReferences.Sequences(document).SelectMany(sequence => sequence.Tracks)
            .SelectMany(track => track.Clips).ToArray();
        var source = clips.Single(c => c.Id == sourceId);
        var target = clips.Single(c => c.Id == targetId);
        if (sourceId == targetId || source.Kind != target.Kind)
        {
            throw new InvalidDataException(LanguageCatalog.Get("ClipLinkSelectSameKind"));
        }
        var group = Id(source, kind) ?? Guid.NewGuid();
        var connected = Assign(source, kind, group);
        return Update(document, clip => clip.Id == sourceId ? connected : clip.Id == targetId
            ? Adopt(Assign(target, kind, group), connected, kind, keepCopiedDrivers: keepCopiedDrivers) : clip);
    }

    /// <summary>Preserves the appearance when unlinking by creating independent effect definitions and scripts.</summary>
    public static ProjectDocument Disconnect(ProjectDocument document, Guid target, ClipLinkKind kind)
    {
        var active = document.Sequence.Tracks.SelectMany(t => t.Clips).Single(c => c.Id == target);
        if (Id(active, kind) is null)
        {
            return document;
        }
        var independent = Assign(active, kind, null);
        if (kind == ClipLinkKind.Effects && (active.Generator is not null || active.Effects.Length > 0))
        {
            var definitions = new Clip(active.Id, active.Name, ClipKind.Effect, 0, active.Duration)
            {
                Generator = active.Generator, Effects = active.Effects, Drivers = active.Drivers, Bakes = active.Bakes
            };
            var source = new TimelineSequence
            {
                Tracks = [new(Guid.NewGuid(), active.Name, TrackKind.Standard) { Clips = [definitions] }]
            };
            document = CompositionCopy.Duplicate(document, source, true, out var sequence);
            var copy = sequence.Tracks[0].Clips[0];
            independent = independent with
            {
                Generator = copy.Generator, Effects = copy.Effects, Drivers = copy.Drivers, Bakes = copy.Bakes
            };
        }
        return Update(document, clip => clip.Id == target ? independent : clip);
    }

    /// <summary>Propagates property changes from one edit. Splitting, trimming and switching timelines leave other instances untouched.</summary>
    public static ProjectDocument Propagate(ProjectDocument previous, ProjectDocument current)
    {
        if (previous.TimelineId != current.TimelineId || previous.Sequence == current.Sequence)
        {
            return current;
        }
        var changes = new Dictionary<(ClipLinkKind Kind, Guid Id, ClipKind Content), Clip>();
        var clips = current.Sequence.Tracks.SelectMany(t => t.Clips).Where(c =>
            c.AnimationLink.HasValue || c.StyleLink.HasValue || c.EffectsLink.HasValue).ToArray();
        if (clips.Length == 0)
        {
            return current;
        }
        var old = previous.Sequence.Tracks.SelectMany(t => t.Clips).ToDictionary(c => c.Id);
        foreach (var clip in clips)
        {
            if (!old.TryGetValue(clip.Id, out var before) || before == clip || before.Kind != clip.Kind ||
                before.Duration != clip.Duration ||
                before.SourceIn != clip.SourceIn)
            {
                continue;
            }
            if (clip.StyleLink is { } style && before.StyleLink == style &&
                (clip.Text != before.Text || clip.Shape != before.Shape || clip.Box != before.Box ||
                    clip.Transform.BlendMode != before.Transform.BlendMode))
            {
                changes[(ClipLinkKind.Style, style, clip.Kind)] = clip;
            }
            if (clip.AnimationLink is { } animation && before.AnimationLink == animation &&
                (clip.Curves != before.Curves || clip.Drivers != before.Drivers || clip.Bakes != before.Bakes ||
                    clip.Text?.Reveal != before.Text?.Reveal ||
                    clip.Text?.Rise != before.Text?.Rise || clip.Shape?.StrokeEnd != before.Shape?.StrokeEnd))
            {
                changes[(ClipLinkKind.Animation, animation, clip.Kind)] = clip;
            }
            if (clip.EffectsLink is { } effects && before.EffectsLink == effects &&
                (clip.Generator != before.Generator || clip.Effects != before.Effects))
            {
                changes[(ClipLinkKind.Effects, effects, clip.Kind)] = clip;
            }
        }
        if (changes.Count == 0)
        {
            return current;
        }
        return Update(current, clip =>
        {
            foreach (var (key, source) in changes)
            {
                // Replacing the main content affects only this instance. Links resume when the same content type returns.
                if (source.Id != clip.Id && clip.Kind == key.Content && Id(clip, key.Kind) == key.Id)
                {
                    clip = Adopt(clip, source, key.Kind, old[source.Id]);
                }
            }
            return clip;
        });
    }

    internal static ProjectDocument Rebase(ProjectDocument previous, ProjectDocument restored, ProjectDocument snapshot)
    {
        var kinds = Enum.GetValues<ClipLinkKind>();
        IEnumerable<(ClipLinkKind, Guid)> Groups(ProjectDocument doc) =>
            doc.Sequence.Tracks.SelectMany(t => t.Clips)
                .SelectMany(clip => kinds.Where(kind => Id(clip, kind).HasValue)
                    .Select(kind => (kind, Id(clip, kind)!.Value)));

        var changes = Groups(previous).ToHashSet();
        changes.SymmetricExceptWith(Groups(restored));
        restored = Propagate(previous, restored);
        if (changes.Count == 0)
        {
            return restored;
        }
        var peers = snapshot.Timelines.Where(t => t.Id != restored.TimelineId).SelectMany(t => t.Sequence.Tracks)
            .SelectMany(t => t.Clips).ToDictionary(c => c.Id);
        return Update(restored, clip =>
        {
            if (!peers.TryGetValue(clip.Id, out var peer))
            {
                return clip;
            }
            foreach (var kind in kinds)
            {
                var from = Id(clip, kind);
                var to = Id(peer, kind);
                if ((from is null || to is null) && (from ?? to) is { } group && changes.Contains((kind, group)))
                {
                    clip = Assign(clip, kind, to);
                }
            }
            return clip;
        });
    }

    private static Clip Assign(Clip clip, ClipLinkKind kind, Guid? group) => kind switch
    {
        ClipLinkKind.Style => clip with { StyleLink = group },
        ClipLinkKind.Animation => clip with { AnimationLink = group },
        ClipLinkKind.Effects => clip with { EffectsLink = group },
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static Clip Adopt(Clip clip, Clip source, ClipLinkKind kind, Clip? before = null,
        bool keepCopiedDrivers = false) => kind switch
    {
        ClipLinkKind.Style => clip with
        {
            Transform = clip.Transform with { BlendMode = source.Transform.BlendMode },
            Text = source.Text is { } style && clip.Text is { } text
                ? style with { Content = text.Content, Runs = text.Runs, Timing = text.Timing,
                    CueMotions = text.CueMotions, Reveal = text.Reveal, Rise = text.Rise } : clip.Text,
            Shape = source.Shape is { } paint && clip.Shape is { } shape ? shape with
            {
                Fill = paint.Fill, GradientEnd = paint.GradientEnd, Stroke = paint.Stroke, StrokeWidth = paint.StrokeWidth,
                Radius = paint.Radius, Glow = paint.Glow
            } : clip.Shape,
            Box = source.Box is { } sourceBox && clip.Box is { } box ? box with { Fit = sourceBox.Fit } : clip.Box
        },
        ClipLinkKind.Animation or ClipLinkKind.Effects => AdoptMotion(clip, source, kind, before, keepCopiedDrivers),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    private static Clip AdoptMotion(Clip clip, Clip source, ClipLinkKind kind, Clip? before, bool keepCopiedDrivers)
    {
        var ids = new Dictionary<Guid, Guid> { [source.Id] = clip.Id };
        var matches = new Dictionary<Guid, (EffectInstance? Target, EffectInstance? Previous)>();
        void Register(EffectInstance effect, EffectInstance? existing, EffectInstance? previous)
        {
            if (kind == ClipLinkKind.Effects || existing?.GraphId == effect.GraphId)
            {
                ids[effect.Id] = existing?.Id ?? Guid.NewGuid();
            }
            matches[effect.Id] = (existing, previous);
        }
        if (source.Generator is { } generator)
        {
            Register(generator, clip.Generator, before?.Generator);
        }
        for (var index = 0; index < source.Effects.Length; index++)
        {
            var effect = source.Effects[index];
            var old = before is null ? index : Array.FindIndex(before.Effects, item => item.Id == effect.Id);
            Register(effect, clip.Effects.ElementAtOrDefault(old), before?.Effects.ElementAtOrDefault(old));
        }

        Dictionary<string, PropertyDriver[]> Drivers(Dictionary<string, PropertyDriver[]> incoming,
            Dictionary<string, PropertyDriver[]>? existing, Dictionary<string, PropertyDriver[]>? previous)
        {
            if (keepCopiedDrivers && existing is not null)
            {
                return existing;
            }
            var copies = PropertyDriver.Remap(incoming, ids);
            if (existing is null || previous is null)
            {
                return copies;
            }
            foreach (var (name, drivers) in incoming)
            {
                if (!previous.TryGetValue(name, out var originals) || !existing.TryGetValue(name, out var targets))
                {
                    continue;
                }
                // The previous snapshot order pairs both sides. After reordering, retain target driver IDs and their local references.
                var pairs = originals.Zip(targets).ToDictionary(pair => pair.First.Id);
                for (var i = 0; i < drivers.Length; i++)
                {
                    if (pairs.TryGetValue(drivers[i].Id, out var pair))
                    {
                        var copy = copies[name][i];
                        copies[name][i] = copy with
                        {
                            Id = pair.Second.Id,
                            Source = pair.First.Source == drivers[i].Source ? pair.Second.Source : copy.Source
                        };
                    }
                }
            }
            return copies;
        }

        if (kind == ClipLinkKind.Animation)
        {
            return clip with
            {
                Curves = Curves(source.Curves),
                Drivers = Drivers(source.Drivers, clip.Drivers, before?.Drivers),
                Bakes = keepCopiedDrivers ? clip.Bakes : PropertyBake.Copy(source.Bakes),
                Text = source.Text is { } motion && clip.Text is { } label
                    ? label with { Reveal = motion.Reveal, Rise = motion.Rise } : clip.Text,
                Shape = source.Shape is { } path && clip.Shape is { } outline
                    ? outline with { StrokeEnd = path.StrokeEnd } : clip.Shape
            };
        }
        EffectInstance AdoptEffect(EffectInstance effect)
        {
            var (existing, previous) = matches[effect.Id];
            return effect with
            {
                Id = ids[effect.Id], Parameters = new(effect.Parameters), VectorParameters = new(effect.VectorParameters),
                ExtendedParameters = effect.ExtendedParameters is { } channels ? new(channels) : null,
                Curves = Curves(effect.Curves), Drivers = Drivers(effect.Drivers, existing?.Drivers, previous?.Drivers),
                Bakes = keepCopiedDrivers && existing != null ? existing.Bakes : PropertyBake.Copy(effect.Bakes),
                Bindings = existing?.GraphId == effect.GraphId ? new(existing.Bindings) : [],
                AdditionalBindings = existing?.GraphId == effect.GraphId
                    ? existing.AdditionalBindings.ToDictionary(p => p.Key, p => p.Value.ToArray()) : []
            };
        }
        return clip with
        {
            Generator = source.Generator is null ? null : AdoptEffect(source.Generator),
            Effects = source.Effects.Select(AdoptEffect).ToArray()
        };
    }

    private static AnimationCurve[] Curves(AnimationCurve[] curves) =>
        curves.Select(c => c with { Keys = [.. c.Keys] }).ToArray();

    private static ProjectDocument Update(ProjectDocument document, Func<Clip, Clip> update)
    {
        TimelineSequence Apply(TimelineSequence sequence)
        {
            var tracks = sequence.Tracks.Select(track =>
            {
                var clips = track.Clips.Select(update).ToArray();
                return clips.SequenceEqual(track.Clips) ? track : track with { Clips = clips };
            }).ToArray();
            return tracks.SequenceEqual(sequence.Tracks) ? sequence : sequence with { Tracks = tracks };
        }
        var timelines = document.Timelines.Select(t =>
        {
            var sequence = t.Id == document.TimelineId ? t.Sequence : Apply(t.Sequence);
            return sequence == t.Sequence ? t : t with { Sequence = sequence };
        }).ToArray();
        return document with { Sequence = Apply(document.Sequence), Timelines = timelines };
    }
}
