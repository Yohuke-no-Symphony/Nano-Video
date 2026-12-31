using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static partial class CompositionResources
{
    public static CompositionResourcePlan Extract(ProjectDocument document, IReadOnlyCollection<Guid> clipIds,
        Guid? trackId, string name, string folder = "Assets")
    {
        var parent = TimelineFiles.Capture(document);
        var sequence = parent.Sequence;
        var selected = clipIds.ToHashSet();
        var whole = selected.Count == 0;
        Track[] rows;
        Track[] roots;
        if (whole)
        {
            var track = sequence.Tracks.SingleOrDefault(t => t.Id == trackId) ?? throw Error("CompositionSelectLayers");
            roots = [track];
            rows = sequence.Tracks.Where(t => sequence.Hierarchy(t).Any(item => item.Id == track.Id)).ToArray();
            selected.UnionWith(rows.SelectMany(t => t.Clips).Select(c => c.Id));
        }
        else
        {
            rows = roots = sequence.Tracks.Where(t => t.Clips.Any(c => selected.Contains(c.Id))).ToArray();
            whole = rows.Length > 1 && rows.SelectMany(t => t.Clips).All(c => selected.Contains(c.Id));
        }
        var clips = rows.SelectMany(t => t.Clips).Where(clip => selected.Contains(clip.Id)).ToArray();
        if (clips.Length != selected.Count)
        {
            throw Changed();
        }
        if (clips.Length == 0)
        {
            throw Error("CompositionSelectLayers");
        }
        var start = clips.Min(c => c.Start);
        var end = clips.Max(c => c.End);
        if (!(start >= 0 && end > start && double.IsFinite(end)))
        {
            throw Error("SequenceInvalidClipTarget");
        }
        var siblings = sequence.Tracks.Where(t => t.ParentId == roots[0].ParentId).ToArray();
        if (!siblings.SkipWhile(t => t.Id != roots[0].Id).Take(roots.Length).SequenceEqual(roots))
        {
            throw Error("CompositionExtractScope");
        }
        foreach (var row in rows)
        {
            EnsureUnlocked(sequence, row);
            if (whole && row.Solo)
            {
                throw Rendering(row.Name);
            }
            if (row.Transitions.Any(t => selected.Contains(t.LeftId) != selected.Contains(t.RightId)))
            {
                throw Error("CompositionExtractTransition");
            }
            if (row.Clips.Any(c => c.Start < end && c.End > start && !selected.Contains(c.Id)))
            {
                throw Error("CompositionExtractScope");
            }
        }

        var queue = CheckOrder(roots, siblings, selected, whole);
        var moved = rows.Select(t => t.Id).ToHashSet();
        var inner = new TimelineSequence
        {
            Tracks = whole
                ? rows.Select(t => t.ParentId is { } id && moved.Contains(id) ? t : t with { ParentId = null }).ToArray()
                : rows.Select(t => new Track(Guid.NewGuid(), t.Name, TrackKind.Standard)
                {
                    Clips = t.Clips.Where(c => selected.Contains(c.Id)).ToArray(),
                    Transitions = t.Transitions.Where(c => selected.Contains(c.LeftId)).ToArray()
                }).ToArray()
        };
        var audible = inner.AudibleTracks().Select(t => t.Id).ToHashSet();
        if (!inner.Tracks.Any(t => t.Clips.Any(c => c.End == end &&
            (c.HasPicture && inner.Hierarchy(t).All(p => p.Visible) || c.HasSound && !c.Muted && audible.Contains(t.Id)))))
        {
            throw Rendering(roots[0].Name);
        }

        var created = TimelineFiles.Create(parent, name, folder: folder);
        var file = created.Timelines.Single(t => t.Id == created.TimelineId);
        var instance = new Clip(Guid.NewGuid(), name, ClipKind.Composition, start, end - start)
        {
            CompositionId = file.Id, SourceDuration = end - start, IncludeAudio = clips.Any(c => c.HasSound),
            RenderQueue = queue
        };
        var resultId = whole ? Guid.NewGuid() : roots[0].Id;
        var outside = new List<Track>();
        foreach (var track in sequence.Tracks)
        {
            if (!moved.Contains(track.Id))
            {
                outside.Add(track);
            }
            else if (!whole)
            {
                var remaining = track.Clips.Where(c => !selected.Contains(c.Id));
                if (track.Id == resultId)
                {
                    remaining = remaining.Append(instance).OrderBy(c => c.Start);
                }
                outside.Add(track with
                {
                    Clips = remaining.ToArray(),
                    Transitions = track.Transitions.Where(t => !selected.Contains(t.LeftId)).ToArray()
                });
            }
            else if (track.Id == roots[0].Id)
            {
                outside.Add(new(resultId, name, TrackKind.Standard)
                {
                    ParentId = track.ParentId, SyncLock = track.SyncLock, RenderQueue = track.RenderQueue, Clips = [instance]
                });
            }
        }

        var outer = sequence with { Tracks = [.. outside] };
        EnsureIsolated(parent, inner, outer, moved, roots[0].Name);
        (inner, outer) = ExtractBindings(inner, outer, instance.Id);
        // Absolute source times keep layer curves, speed changes, trims and track-level envelopes aligned.
        // The child range supplies the offset once, including when the instance is mixed as nested audio.
        var target = file with
        {
            Sequence = SequenceCopy.Duplicate(inner, links: Links(inner).Distinct().ToDictionary(id => id), preserveIds: true),
            Range = new(start, end)
        };
        var changed = parent with { Sequence = outer, Timelines = [.. parent.Timelines, target] };
        return Review(parent, changed, target, resultId, instance);
    }

    private static int? CheckOrder(Track[] roots, Track[] siblings, HashSet<Guid> selected, bool whole)
    {
        var group = roots[0].Kind == TrackKind.Group;
        if (whole && roots.Any(t => t.SyncLock != roots[0].SyncLock))
        {
            throw Rendering(roots[0].Name);
        }
        if (group)
        {
            if (roots[0].Transform.BlendMode != BlendMode.Normal)
            {
                throw Rendering(roots[0].Name);
            }
            return null;
        }
        var clips = roots.SelectMany(t => t.Clips).Where(c => selected.Contains(c.Id)).ToArray();
        if (!whole && roots.Length == 1 && roots[0].Effects.Length != 0 &&
            (clips.Any(c => !c.HasPicture) || clips.Zip(clips.Skip(1)).Any(pair => pair.First.End < pair.Second.Start)))
        {
            throw Rendering(roots[0].Name);
        }
        if (roots.Length > 1)
        {
            // Collapsing sibling slots changes the automatic queues relative to manual overrides.
            if (siblings.Any(t => t.RenderQueue.HasValue || t.Clips.Any(c => c.QueueSourceId.HasValue || c.RenderQueue.HasValue)))
            {
                throw Rendering(roots[0].Name);
            }
            if (!whole && roots.FirstOrDefault(t => t.Transform != new ClipTransform() || t.Effects.Length != 0 ||
                t.Bakes.Count != 0 || t.Drivers.Count != 0 || t.Curves.Length != 0 || t.Components.Length != 0 ||
                t.Muted || t.Solo || !t.Visible || t.Volume != 1 || t.SyncLock) is { } processed)
            {
                throw Rendering(processed.Name);
            }
        }
        if (clips.Any(c => c.QueueSourceId.HasValue || c.RenderQueue != clips[0].RenderQueue))
        {
            throw Rendering(roots[0].Name);
        }
        var blended = clips.FirstOrDefault(c => c.Kind == ClipKind.Adjustment || c.Transform.BlendMode != BlendMode.Normal);
        if (blended is not null || whole && roots.Any(t => t.Transform.BlendMode != BlendMode.Normal))
        {
            if (roots[^1].Id != siblings[^1].Id || siblings.Any(t => t.RenderQueue.HasValue ||
                t.Clips.Any(c => c.QueueSourceId.HasValue || c.RenderQueue.HasValue)))
            {
                throw Rendering(blended?.Name ?? roots[0].Name);
            }
        }
        return clips[0].RenderQueue;
    }
}
