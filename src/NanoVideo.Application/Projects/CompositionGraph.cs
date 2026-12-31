using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

/// <summary>Resolves nested composition dependencies and per-instance fields while preserving defaults on the source timeline.</summary>
public static class CompositionGraph
{
    /// <summary>Lists compositions eligible for insertion into the active timeline. Excludes the timeline itself and all direct or indirect parents.</summary>
    public static TimelineDocument[] Candidates(ProjectDocument document)
    {
        var parents = document.Timelines.Where(t => t.Id != document.TimelineId)
            .SelectMany(t => t.Sequence.Tracks.SelectMany(track => track.Clips)
                .Where(c => c.Kind == ClipKind.Composition && c.CompositionId.HasValue)
                .Select(c => (Child: c.CompositionId!.Value, Parent: t.Id)))
            .ToLookup(edge => edge.Child, edge => edge.Parent);
        var ancestors = new HashSet<Guid>();
        var pending = new Queue<Guid>();
        pending.Enqueue(document.TimelineId);
        while (pending.TryDequeue(out var id))
        {
            if (ancestors.Add(id))
            {
                foreach (var parent in parents[id])
                {
                    pending.Enqueue(parent);
                }
            }
        }
        return document.Timelines.Where(t => !ancestors.Contains(t.Id)).ToArray();
    }

    /// <summary>Checks reference integrity and cycles, including unsaved edits on the current timeline.</summary>
    public static void Validate(ProjectDocument document)
    {
        var timelines = document.Timelines.ToDictionary(t => t.Id);
        var done = new HashSet<Guid>();
        var active = new HashSet<Guid>();
        var path = new List<string>();
        void Visit(Guid id, string name, TimelineSequence sequence)
        {
            if (done.Contains(id))
            {
                return;
            }
            if (!active.Add(id))
            {
                throw new InvalidDataException(LanguageCatalog.Format("CompositionCircularReference",
                    string.Join(" → ", path.Append(name))));
            }
            TimelineBlackboardEditor.Validate(sequence);
            path.Add(name);
            foreach (var clip in sequence.Tracks.SelectMany(t => t.Clips))
            {
                if (clip.Text is { } text && !TextTiming.Valid(text))
                {
                    throw new InvalidDataException($"{name} → {clip.Name} · {LanguageCatalog.Get("TextTimingConflict")}");
                }
                if (clip.Kind != ClipKind.Composition)
                {
                    continue;
                }
                if (clip.CompositionId is not { } child || !timelines.TryGetValue(child, out var timeline))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("CompositionMissingReference",
                        string.Join(" → ", path.Append(clip.Name))));
                }
                if (clip.Speed <= 0 || !double.IsFinite(clip.Speed))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("CompositionSpeedInvalid", clip.Name));
                }
                Visit(child, timeline.Name, timeline.Sequence);
            }
            active.Remove(id);
            path.RemoveAt(path.Count - 1);
            done.Add(id);
        }
        Visit(document.TimelineId, document.TimelineName, document.Sequence);
        foreach (var timeline in document.Timelines)
        {
            Visit(timeline.Id, timeline.Name, timeline.Sequence);
        }
    }

    /// <summary>Gets a nested composition snapshot for the current instance while preserving its source timeline and sibling instances.</summary>
    public static ProjectDocument Resolve(ProjectDocument document, Clip instance)
    {
        if (instance.Kind != ClipKind.Composition || instance.CompositionId is not { } id)
        {
            throw new InvalidDataException(LanguageCatalog.Format("CompositionMissingTimeline", instance.Name));
        }
        var result = TimelineFiles.Activate(document, id);
        if (instance.TextOverrides.Count == 0 && instance.ImageOverrides.Count == 0)
        {
            return BlackboardResolver.Apply(CompositionProperties.Resolve(result, instance.PropertyOverrides), instance.BlackboardInputs);
        }
        Clip Apply(Clip field)
        {
            // FieldName controls visibility in the public list. Existing overrides stay bound to the original clip ID after hiding the field.
            if (field.Kind == ClipKind.Text && field.Text is { } text && instance.TextOverrides.TryGetValue(field.Id, out var content))
            {
                return field with { Text = TextStyles.Replace(text, content) };
            }
            if (field.Kind == ClipKind.Image && instance.ImageOverrides.TryGetValue(field.Id, out var image))
            {
                if (!document.Assets.Any(a => a.Id == image && a.Kind == AssetKind.Image))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("CompositionMissingImage",
                        instance.Name, field.FieldName ?? field.Name));
                }
                return field with { AssetId = image };
            }
            return field;
        }
        var legacy = result with
        {
            Sequence = result.Sequence with
            {
                Tracks = result.Sequence.Tracks.Select(track => track with { Clips = track.Clips.Select(Apply).ToArray() }).ToArray()
            }
        };
        return BlackboardResolver.Apply(CompositionProperties.Resolve(legacy, instance.PropertyOverrides), instance.BlackboardInputs);
    }

    /// <summary>Creates independent editable assets for newly pasted clips while preserving clip positions and IDs.</summary>
    public static ProjectDocument CloneAssets(ProjectDocument document, Guid[] clipIds)
    {
        var selected = clipIds.ToHashSet();
        var clips = document.Sequence.Tracks.SelectMany(t => t.Clips).Where(c => selected.Contains(c.Id)).ToArray();
        if (clips.Length == 0)
        {
            return document;
        }
        var transitions = document.Sequence.Tracks.SelectMany(t => t.Transitions)
            .Where(t => selected.Contains(t.LeftId) && selected.Contains(t.RightId)).ToArray();
        var source = new TimelineSequence
        {
            Blackboard = new()
            {
                Bindings = document.Sequence.Blackboard.Bindings.Where(b =>
                    selected.Contains(b.Address.InstancePath.FirstOrDefault(b.Address.Target.ObjectId))).ToArray()
            },
            Tracks = [new(Guid.NewGuid(), "", TrackKind.Standard) { Clips = clips, Transitions = transitions }]
        };
        var copied = CompositionCopy.Duplicate(document, source, true, out var copy);
        var replacements = copy.Tracks.Single().Clips.ToDictionary(c => c.Id);
        var cuts = copy.Tracks.Single().Transitions.ToDictionary(t => t.Id);
        var result = copied with
        {
            Sequence = document.Sequence with
            {
                Blackboard = document.Sequence.Blackboard with
                {
                    Bindings = document.Sequence.Blackboard.Bindings.Except(source.Blackboard.Bindings)
                        .Concat(copy.Blackboard.Bindings).ToArray()
                },
                Tracks = document.Sequence.Tracks.Select(track => track with
                {
                    Clips = track.Clips.Select(clip => replacements.GetValueOrDefault(clip.Id, clip)).ToArray(),
                    Transitions = track.Transitions.Select(t => cuts.GetValueOrDefault(t.Id, t)).ToArray()
                }).ToArray()
            }
        };
        Validate(result);
        return result;
    }

    /// <summary>Maps timing and volume levels for active audio in nested compositions and sends the result to the standard clip mixer.</summary>
    public static ProjectDocument MixDocument(ProjectDocument document)
    {
        document = BlackboardResolver.Apply(document);
        if (!document.Sequence.Tracks.SelectMany(t => t.Clips).Any(c => c.Kind == ClipKind.Composition))
        {
            return document;
        }
        Validate(document);
        return CompositionAudio.Flatten(document);
    }
}
