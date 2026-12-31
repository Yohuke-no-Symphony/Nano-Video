using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpEditBatch(McpCall call)
{
    private readonly Guid? timelineId = McpEditArguments.Scope(call.Args);
    private readonly Dictionary<string, Guid> created = new(StringComparer.Ordinal);
    private readonly HashSet<Guid> affected = [];
    private readonly List<object> results = [];
    private readonly Dictionary<Guid, SourceMediaInfo> probes = [];

    internal async Task<object> RunAsync()
    {
        var operations = new McpEditArguments(call.Args).Get("operations");
        if (operations.ValueKind != JsonValueKind.Array || operations.GetArrayLength() == 0)
        {
            throw McpInputs.Invalid("operations");
        }
        var dryRun = McpInputs.Flag(call.Args, "dryRun");
        var studio = call.Studio;
        if (timelineId.HasValue && !studio.Document.Timelines.Any(line => line.Id == timelineId))
        {
            throw Missing("timelineId", timelineId.Value);
        }
        var index = 0;
        string? name = null;
        ProjectEditPlan plan;
        try
        {
            foreach (var item in operations.EnumerateArray())
            {
                call.Token.ThrowIfCancellationRequested();
                if (item.ValueKind != JsonValueKind.Object)
                {
                    throw McpInputs.Invalid("operations[]");
                }
                var input = new McpEditArguments(item, created);
                name = input.Text("op");
                if (name is "clip_insert" or "content_replace" && input.Has("assetId"))
                {
                    var id = input.Id("assetId");
                    if (!probes.ContainsKey(id))
                    {
                        var file = studio.File ?? throw new McpFailure("project_not_open", "Open a project first.");
                        var asset = file.Document.Assets.SingleOrDefault(a => a.Id == id) ?? throw Missing("assetId", id);
                        probes[id] = await SourceMediaInfo.ReadAsync(file, asset, call.Token);
                        call.Check();
                    }
                }
                index++;
            }
            call.Check();
            index = 0;
            plan = studio.Edits.Plan(timelineId, document =>
            {
                foreach (var item in operations.EnumerateArray())
                {
                    call.Token.ThrowIfCancellationRequested();
                    var input = new McpEditArguments(item, created);
                    name = input.Text("op");
                    if (input.Has("timelineId") && input.Id("timelineId") != timelineId ||
                        input.Has("scope") && McpEditArguments.Scope(item) != timelineId)
                    {
                        throw Mixed();
                    }
                    McpEditSchema.Validate(input, name);
                    document = Execute(document, input, name, index);
                    index++;
                }
                var last = operations.GetArrayLength() - 1;
                foreach (var (graphId, operationIndex) in changedGraphs)
                {
                    index = operationIndex;
                    name = operations[index].GetProperty("op").GetString();
                    ValidateGraph(document, graphId);
                }
                index = last;
                name = operations[last].GetProperty("op").GetString();
                if (timelineId.HasValue && document.Graphs.Any(graph => graph.Definition is not null))
                {
                    PropertyFrame.Validate(LayerEffectRuntime.Expand(document).Sequence);
                }
                return document;
            });
            if (timelineId is { } targetId)
            {
                var before = ProjectEditPlan.Select(studio.Document, targetId);
                if (plan.OtherTimelines.Count != 0)
                {
                    throw new McpFailure("mixed_history_scope", "The linked change affects independent timelines.",
                        new { timelineId, otherTimelines = plan.OtherTimelines });
                }
                CollectEffects(before.Sequence, plan.PreviewSequence);
            }
        }
        catch (Exception error) when (error is McpFailure or InvalidOperationException or ArgumentException
            or InvalidDataException or IOException or OverflowException or KeyNotFoundException or JsonException)
        {
            var failure = error as McpFailure;
            var code = failure?.Code ?? (error.Message == UiLanguage.Get("SequenceTrackLocked") ||
                error.Message == UiLanguage.Get("SequenceLockedTrack") ? "track_locked" :
                error is FileNotFoundException ? "missing_media" : "invalid_edit");
            var operationIndex = Math.Min(index, operations.GetArrayLength() - 1);
            var ids = operations[operationIndex].ValueKind == JsonValueKind.Object
                ? operations[operationIndex].EnumerateObject().Where(p => p.Name.EndsWith("Id", StringComparison.Ordinal) &&
                    p.Value.ValueKind == JsonValueKind.String).DistinctBy(p => p.Name)
                    .ToDictionary(p => p.Name, p => p.Value.GetString()) : null;
            throw new McpFailure(code, error.Message, new { operationIndex, op = name, ids, reason = failure?.Details });
        }
        Guid? editId = null;
        call.Check();
        if (!dryRun && plan.HasChanges)
        {
            call.EnterCommit();
            editId = studio.Edits.Commit(plan, "HistoryMcp");
        }
        return new
        {
            dryRun, changed = plan.HasChanges, committed = editId.HasValue, scope = call.Args.GetProperty("scope"),
            editId, tempIds = created, affectedIds = plan.HasChanges ? affected.Order().ToArray() : [], results
        };
    }

    private ProjectDocument Execute(ProjectDocument document, McpEditArguments input, string op, int operationIndex)
    {
        if (op is "variable_add" or "variable_update" or "variable_remove" or "variable_bind" or "variable_unbind" or "variable_reset")
        {
            return timelineId.HasValue ? EditBlackboard(document, input, op) : throw Mixed();
        }
        if (op is "track_add" or "track_update" or "track_move" or "track_remove" or "timeline_configure" or
            "clip_insert" or "clip_move" or "clip_trim" or "clip_split" or "clip_delete" or "text_set" or
            "clip_empty_add" or "content_replace" or "mask_set" or "marker_set" or "marker_remove" or "transition_set" or
            "transition_apply" or "transition_remove" or "override_restore" or "override_discard" or "generator_discard")
        {
            if (timelineId is null)
            {
                throw Mixed();
            }
            return EditTimeline(document, input, op);
        }
        if (op is "graph_add" or "graph_extract" or "node_add" or "node_update" or "node_remove" or "edge_connect" or "edge_disconnect")
        {
            return EditGraph(document, input, op, operationIndex);
        }
        return EditProperty(document, input, op, operationIndex);
    }

    private static McpFailure Missing(string field, Guid id) =>
        new("invalid_reference", $"Unknown {field} in the selected scope.", new { field, id });

    private static McpFailure Mixed() =>
        new("mixed_history_scope", "Submit separate operations for each timeline and the project.");

    private Guid Register(McpEditArguments input, Guid id)
    {
        if (input.Optional("tempId") is { } name && (Guid.TryParse(name, out _) || !created.TryAdd(name, id)))
        {
            throw McpInputs.Invalid("tempId");
        }
        affected.Add(id);
        return id;
    }

    private void CollectEffects(TimelineSequence before, TimelineSequence after)
    {
        Compare(before.Tracks, after.Tracks, track => track.Id);
        Compare(before.Tracks.SelectMany(t => t.Clips), after.Tracks.SelectMany(t => t.Clips), c => c.Id);
        Compare(before.Tracks.SelectMany(TimelineProperties.Instances), after.Tracks.SelectMany(TimelineProperties.Instances), e => e.Id);
        Compare(ProjectReferences.Components(before), ProjectReferences.Components(after), component => component.Id);
        Compare(before.Markers, after.Markers, m => m.Id);
        Compare(before.Blackboard.Variables, after.Blackboard.Variables, v => v.Id);
        if (before.AlignmentMarkerId != after.AlignmentMarkerId && before.AlignmentMarkerId is { } oldMarker)
        {
            affected.Add(oldMarker);
        }
        void Compare<T>(IEnumerable<T> prior, IEnumerable<T> next, Func<T, Guid> identify)
        {
            var references = prior.ToDictionary(identify);
            foreach (var item in next)
            {
                var id = identify(item);
                if (!references.Remove(id, out var old) || !JsonElement.DeepEquals(JsonSerializer.SerializeToElement(old),
                    JsonSerializer.SerializeToElement(item)))
                {
                    affected.Add(id);
                }
            }
            affected.UnionWith(references.Keys);
        }
    }
}
