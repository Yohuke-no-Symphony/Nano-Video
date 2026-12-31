using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed class ProjectEditPlan
{
    private readonly ProjectDocument original;
    private readonly ProjectDocument proposed;
    private readonly JsonElement before;
    private readonly JsonElement after;
    private readonly long revision;
    private readonly Guid session;

    private ProjectEditPlan(ProjectDocument document, long revision, Guid? timelineId,
        Func<ProjectDocument, ProjectDocument> edit, Guid session)
    {
        original = document;
        this.revision = revision;
        this.session = session;
        TimelineId = timelineId;
        before = Freeze(document);
        var selected = Select(document, timelineId);
        var initial = ReferenceEquals(document, selected) ? before : Freeze(selected);
        var input = Read(initial);
        var candidate = edit(input);
        // Keep mutable collections out of the workbench. In-place changes would also destroy original values needed for lock checks and linked updates.
        if (!JsonElement.DeepEquals(initial, Freeze(input)))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("ScriptEditorToolStale"));
        }
        var result = ValidateAndComplete(input, candidate, timelineId);
        after = Freeze(result);
        HasChanges = !JsonElement.DeepEquals(initial, after);
        proposed = HasChanges ? RestoreReferences(selected, input, result, Read(after)) : selected;
        OtherTimelines = proposed.Timelines == selected.Timelines ? [] : selected.Timelines
            .Where(t => t.Id != timelineId)
            .Join(proposed.Timelines, t => t.Id, t => t.Id, (a, b) => (a, b))
            .Where(pair => pair.a.Sequence != pair.b.Sequence &&
                !JsonElement.DeepEquals(JsonSerializer.SerializeToElement(pair.a.Sequence),
                    JsonSerializer.SerializeToElement(pair.b.Sequence)))
            .Select(pair => pair.a.Id).ToArray();
    }

    public Guid? TimelineId { get; }
    public bool HasChanges { get; }
    public ProjectDocument Before => Read(before);
    public ProjectDocument After => Read(after);
    public IReadOnlyList<Guid> OtherTimelines { get; }
    public TimelineSequence PreviewSequence => after.GetProperty(nameof(ProjectDocument.Sequence)).Deserialize<TimelineSequence>()!;

    public static ProjectEditPlan Preview(ProjectDocument document, long revision, Guid? timelineId,
        Func<ProjectDocument, ProjectDocument> edit, Guid session = default) =>
        new(document, revision, timelineId, edit, session);

    public ProjectDocument Apply(ProjectDocument live, long currentRevision, Guid currentSession = default)
    {
        // File counts and focus miss in-place dictionary edits. Never apply a stale operation to a reopened work with the same name.
        if (!ReferenceEquals(original, live) || currentRevision != revision || currentSession != session ||
            !JsonElement.DeepEquals(before, Freeze(live)) || !JsonElement.DeepEquals(after, Freeze(proposed)))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("ScriptEditorToolStale"));
        }
        return HasChanges ? proposed : live;
    }

    public static ProjectDocument Select(ProjectDocument document, Guid? timelineId) =>
        timelineId is { } id && id != document.TimelineId ? TimelineFiles.Select(document, id) : document;

    internal static ProjectDocument ValidateAndComplete(ProjectDocument input, ProjectDocument candidate, Guid? timelineId)
    {
        CheckScope(input, candidate, timelineId);
        ValidateEditedTracks(input.Sequence, candidate.Sequence);
        return Complete(input, candidate);
    }

    private static void ValidateEditedTracks(TimelineSequence previous, TimelineSequence next)
    {
        if (previous.Tracks == next.Tracks)
        {
            return;
        }
        var current = next.Tracks.ToDictionary(t => t.Id);
        foreach (var track in previous.Tracks)
        {
            var edited = current.GetValueOrDefault(track.Id);
            if (edited == track || !TimelineProperties.IsLocked(previous, track))
            {
                continue;
            }
            if (track.Locked && edited == (track with { Locked = false }) &&
                !previous.Hierarchy(track).Skip(1).Any(parent => parent.Locked))
            {
                continue;
            }
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceTrackLocked"));
        }
        var existing = previous.Tracks.Select(t => t.Id).ToHashSet();
        if (next.Tracks.Any(t => !existing.Contains(t.Id) && next.Hierarchy(t).Skip(1)
            .Any(parent => parent.Locked && existing.Contains(parent.Id) &&
                previous.Tracks.Any(old => old.Id == parent.Id && old.Locked))))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceTrackLocked"));
        }
    }

    // Reconnect only unchanged objects to preserve timeline history, render caches and resource revisions. Use frozen results for changed objects.
    private static ProjectDocument RestoreReferences(ProjectDocument live, ProjectDocument input, ProjectDocument result,
        ProjectDocument frozen)
    {
        var sequence = result.Sequence == input.Sequence ? live.Sequence : frozen.Sequence with
        {
            Tracks = Restore(live.Sequence.Tracks, input.Sequence.Tracks, result.Sequence.Tracks, frozen.Sequence.Tracks),
            Controllers = Restore(live.Sequence.Controllers, input.Sequence.Controllers, result.Sequence.Controllers, frozen.Sequence.Controllers),
            Markers = Restore(live.Sequence.Markers, input.Sequence.Markers, result.Sequence.Markers, frozen.Sequence.Markers),
            Parameters = Restore(live.Sequence.Parameters, input.Sequence.Parameters, result.Sequence.Parameters, frozen.Sequence.Parameters)
        };
        return frozen with
        {
            Sequence = sequence,
            Timelines = Restore(live.Timelines, input.Timelines, result.Timelines, frozen.Timelines),
            Graph = input.Graph == result.Graph ? live.Graph : frozen.Graph,
            Graphs = Restore(live.Graphs, input.Graphs, result.Graphs, frozen.Graphs),
            Scripts = Restore(live.Scripts, input.Scripts, result.Scripts, frozen.Scripts),
            Resources = Restore(live.Resources, input.Resources, result.Resources, frozen.Resources),
            Assets = Restore(live.Assets, input.Assets, result.Assets, frozen.Assets),
            Folders = Restore(live.Folders, input.Folders, result.Folders, frozen.Folders),
            ScriptFolderIds = input.ScriptFolderIds == result.ScriptFolderIds ? live.ScriptFolderIds : frozen.ScriptFolderIds,
            AssetFolderIds = input.AssetFolderIds == result.AssetFolderIds ? live.AssetFolderIds : frozen.AssetFolderIds,
            Subclips = Restore(live.Subclips, input.Subclips, result.Subclips, frozen.Subclips),
            TimelineFiles = Restore(live.TimelineFiles, input.TimelineFiles, result.TimelineFiles, frozen.TimelineFiles),
            GraphFiles = Restore(live.GraphFiles, input.GraphFiles, result.GraphFiles, frozen.GraphFiles)
        };

        static T[] Restore<T>(T[] original, T[] copy, T[] changed, T[] values) where T : class
        {
            if (copy == changed)
            {
                return original;
            }
            var prior = new Dictionary<T, T>(ReferenceEqualityComparer.Instance);
            for (var i = 0; i < copy.Length; i++)
            {
                prior[copy[i]] = original[i];
            }
            for (var i = 0; i < changed.Length; i++)
            {
                if (prior.TryGetValue(changed[i], out var item))
                {
                    values[i] = item;
                }
            }
            return values;
        }
    }

    public static ProjectDocument Complete(ProjectDocument previous, ProjectDocument next)
    {
        if (previous == next)
        {
            return previous;
        }
        var result = ClipLinks.Propagate(previous, next);
        if (result.Sequence != previous.Sequence)
        {
            ValidateLinkedTracks(next.Sequence, result.Sequence);
            PropertyFrame.Validate(result.Sequence);
        }
        if (!ReferenceEquals(result.Timelines, next.Timelines))
        {
            var prior = next.Timelines.ToDictionary(t => t.Id);
            foreach (var line in result.Timelines)
            {
                if (prior.TryGetValue(line.Id, out var old) && old.Sequence != line.Sequence)
                {
                    ValidateLinkedTracks(old.Sequence, line.Sequence);
                    PropertyFrame.Validate(line.Sequence);
                }
            }
        }
        CompositionGraph.Validate(result);
        return AssetFolders.Prune(result);
    }

    private static void ValidateLinkedTracks(TimelineSequence previous, TimelineSequence next)
    {
        if (next == previous)
        {
            return;
        }
        var tracks = previous.Tracks.ToDictionary(track => track.Id);
        foreach (var track in next.Tracks)
        {
            if (tracks.TryGetValue(track.Id, out var old) && old != track && TimelineProperties.IsLocked(previous, old))
            {
                throw new InvalidOperationException(LanguageCatalog.Get("SequenceTrackLocked"));
            }
        }
    }

    private static void CheckScope(ProjectDocument input, ProjectDocument candidate, Guid? timelineId)
    {
        var timeline = input with
        {
            Width = candidate.Width, Height = candidate.Height, FrameRate = candidate.FrameRate,
            Range = candidate.Range, Sequence = candidate.Sequence, Export = candidate.Export
        };
        if (timelineId.HasValue ? timeline != candidate : timeline != input ||
            input.Timelines != candidate.Timelines || input.TimelineId != candidate.TimelineId)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("EditMixedScope"));
        }
    }

    // The project manifest omits active timelines and graphs. Preserve them explicitly in preview snapshots.
    private static JsonElement Freeze(ProjectDocument document) =>
        JsonSerializer.SerializeToElement(new { Project = document, document.Sequence, document.Graph });

    private static ProjectDocument Read(JsonElement state) => state.GetProperty("Project").Deserialize<ProjectDocument>()! with
    {
        Sequence = state.GetProperty(nameof(ProjectDocument.Sequence)).Deserialize<TimelineSequence>()!,
        Graph = state.GetProperty(nameof(ProjectDocument.Graph)).Deserialize<NodeGraph>()
    };
}
