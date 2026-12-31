using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using static NanoVideo.Desktop.Automation.McpInputs;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpDesktopAutomation
{
    partial void RegisterQueries()
    {
        Register("get_project", McpAccess.Read, "Read the working copy, active timeline and unsaved or pending changes.",
            Schema("{}"), QueryProjectAsync);
        RegisterAssetTools();
        Register("list_references", McpAccess.Read,
            "Find uses of one assetId, timelineId, graphId, effectId, componentId or resourceId, including nested compositions and shared definitions.",
            PageSchema("""
            {
              "assetId":{"type":"string"},"timelineId":{"type":"string"},"graphId":{"type":"string"},
              "effectId":{"type":"string"},"componentId":{"type":"string"},"resourceId":{"type":"string"}
            }
            """), QueryProjectAsync);
        Register("list_timelines", McpAccess.Read, "List timeline files, composition references, variant links and active state.",
            PageSchema("{}"), QueryProjectAsync);
        Register("get_timeline", McpAccess.Read, "Read a timeline's canvas, frame rate, track tree, markers and export settings without activating it.",
            Schema("""{"timelineId":{"type":"string"}}""", "timelineId"), QueryProjectAsync);
        Register("get_timeline_blackboard", McpAccess.Read,
            "Read timeline variables, typed defaults, target addresses and the alignment marker without activating the timeline.",
            Schema("""{"timelineId":{"type":"string"}}""", "timelineId"), QueryProjectAsync);
        Register("list_clips", McpAccess.Read, "Page clips on a timeline, optionally by track and overlapping interval [start, end) in seconds.",
            PageSchema("""
            {
              "timelineId":{"type":"string"},"trackId":{"type":"string"},
              "start":{"type":"number","minimum":0},"end":{"type":"number","minimum":0}
            }
            """, "timelineId"), QueryProjectAsync);
        Register("get_clip", McpAccess.Read, "Read clip details, transitions, components, links and suspended overrides. " +
            "Set includeOverrideTargets to list compatible destinations for override_restore.",
            Schema("""
            {
              "timelineId":{"type":"string"},"clipId":{"type":"string"},
              "includeOverrideTargets":{"type":"boolean","default":false}
            }
            """, "timelineId", "clipId"), QueryProjectAsync);
        Register("list_component_types", McpAccess.Read, "Discover built-in roles, graph requirements and compiled C# " +
            "component declarations. Supply timelineId and hostId to inspect attachment constraints. Never executes scripts.",
            PageSchema("""{"timelineId":{"type":"string"},"hostId":{"type":"string"}}"""), McpComponentTools.ListAsync);
    }

    private static async Task<object> QueryProjectAsync(McpCall call)
    {
        var studio = call.Studio;
        var file = studio.File!;
        var document = TimelineFiles.Capture(studio.Document);
        var revision = studio.Revision;
        if (call.Name == "get_project")
        {
            var external = await Task.Run(() => TimelineFiles.HasExternalChanges(file), call.Token);
            RequireSnapshot();
            return new
            {
                file.Path, document.Name, document.Width, document.Height, document.FrameRate, document.TimelineId, document.TimelineName,
                document.FormatVersion, hasExternalChanges = external || studio.HasPendingRefresh,
                assetCount = document.Assets.Length, resourceCount = document.Resources.Length, scriptCount = document.Scripts.Length,
                timelineCount = document.Timelines.Length, graphCount = document.Graphs.Length,
                folders = AssetFolders.All(document).Select(f => new { folderId = f.Id, f.ParentId, f.Name })
            };
        }

        // Compatible material targets use the same trust state and shader reflection as the inspector.
        var result = call.Name == "get_clip" && Flag(call.Args, "includeOverrideTargets")
            ? QuerySnapshot(call, document)
            : await Task.Run(() => QuerySnapshot(call, document), call.Token);
        RequireSnapshot();
        return result;

        void RequireSnapshot()
        {
            call.Check();
            if (!ReferenceEquals(studio.File, file) || studio.Revision != revision)
            {
                throw new McpFailure("revision_conflict", "The working copy changed during the query. Read it again.");
            }
        }
    }

    private static object QuerySnapshot(McpCall call, ProjectDocument document)
    {
        var args = call.Args;
        switch (call.Name)
        {
            case "list_references":
                var targets = new[] { "assetId", "timelineId", "graphId", "effectId", "componentId", "resourceId" }
                    .Where(key => args.TryGetProperty(key, out _)).ToArray();
                if (targets.Length != 1)
                {
                    throw Invalid("assetId");
                }
                var target = Id(args, targets[0]);
                return call.Page(McpProjectReferences.Find(document, target, call.Token), "references");
            case "list_timelines":
                var children = document.Timelines.ToDictionary(t => t.Id, t =>
                    t.Sequence.Tracks.SelectMany(track => track.Clips).Select(c => c.CompositionId).OfType<Guid>().Distinct().ToArray());
                return call.Page(document.Timelines.Select(item => new
                {
                    timelineId = item.Id, item.Name, item.Path, active = item.Id == document.TimelineId, item.Width, item.Height,
                    item.FrameRate, children = children[item.Id],
                    parents = children.Where(pair => pair.Value.Contains(item.Id)).Select(pair => pair.Key).ToArray(),
                    variantSourceId = item.Variant?.SourceId, baseVersion = item.Variant?.BaseVersion,
                    variants = document.Timelines.Where(row => row.Variant?.SourceId == item.Id).Select(row => row.Id).ToArray()
                }), "timelines");
        }

        var id = Id(args, "timelineId");
        var timeline = document.Timelines.SingleOrDefault(item => item.Id == id) ??
            throw new McpFailure("invalid_reference", "Unknown timelineId.", new { timelineId = id });
        var sequence = timeline.Sequence;
        if (call.Name == "get_timeline_blackboard")
        {
            return new
            {
                timelineId = id, sequence.AlignmentMarkerId,
                variables = sequence.Blackboard.Variables.Select(variable => new
                {
                    variableId = variable.Id, variable.Name, variable.Kind, variable.IsPublic, variable.AssetKind,
                    variable.Choices, field = TimelineBlackboard.Key(variable.Id),
                    defaultValue = McpPropertyRules.VariableValue(variable.DefaultValue)
                }).ToArray(),
                bindings = sequence.Blackboard.Bindings.Select(binding => new
                {
                    binding.VariableId, binding.Address.Target.ObjectId,
                    field = binding.Address.Target.Property, binding.Address.InstancePath
                }).ToArray()
            };
        }
        if (call.Name == "get_timeline")
        {
            return new
            {
                timelineId = timeline.Id, timeline.Name, timeline.Path, timeline.Width, timeline.Height, timeline.FrameRate,
                timeline.Range, timeline.Export, sequence.Markers, sequence.AlignmentMarkerId, sequence.Parameters,
                active = document.TimelineId == id, variantSourceId = timeline.Variant?.SourceId,
                tracks = sequence.Tracks.Select(track => new
                {
                    trackId = track.Id, track.Name, track.Kind, track.ParentId, track.Locked,
                    effectiveLock = TimelineProperties.IsLocked(sequence, track), track.SyncLock, track.Visible,
                    track.Muted, track.Solo, track.Volume, track.RenderQueue, clipCount = track.Clips.Length,
                    effectIds = track.Effects.Select(effect => effect.Id), componentIds = track.Components.Select(component => component.Id)
                }).ToArray(),
                controllers = sequence.Controllers.Select(controller => new
                {
                    controllerId = controller.Id, controller.Name, controller.AssetId, controller.TrackId
                }).ToArray()
            };
        }
        if (call.Name == "list_clips")
        {
            var trackId = OptionalId(args, "trackId");
            if (trackId.HasValue && sequence.Tracks.All(t => t.Id != trackId))
            {
                throw new McpFailure("invalid_reference", "Unknown trackId.", new { trackId });
            }
            var input = new McpEditArguments(args);
            var start = input.Has("start") ? input.Number("start") : 0;
            var end = input.Has("end") ? input.Number("end") : double.PositiveInfinity;
            if (start < 0 || end <= start)
            {
                throw Invalid("start/end");
            }
            var clips = from track in sequence.Tracks
                        where trackId is null || track.Id == trackId
                        from clip in track.Clips
                        where clip.Start < end && clip.End > start
                        select new
                        {
                            timelineId = id, trackId = track.Id, clipId = clip.Id, clip.Name, clip.Kind,
                            clip.Start, clip.Duration, clip.End, clip.AssetId, clip.CompositionId, clip.SourceIn, clip.Speed,
                            suspendedGeneratorCount = clip.SuspendedGenerators?.Length ?? 0,
                            suspendedOverrideCount = clip.SuspendedOverrides?.Length ?? 0
                        };
            return call.Page(clips, "clips");
        }
        var clipId = Id(args, "clipId");
        foreach (var track in sequence.Tracks)
        {
            if (track.Clips.FirstOrDefault(item => item.Id == clipId) is not { } clip)
            {
                continue;
            }
            var targets = Flag(args, "includeOverrideTargets") && clip.SuspendedOverrides is { Length: > 0 }
                ? call.Studio.SuspendedTargets(ProjectEditPlan.Select(document, id), clip) : null;
            return new
            {
                timelineId = id, trackId = track.Id, clipId, clip.Name, clip.Kind, clip.Start, clip.End, clip.Duration,
                clip.AssetId, clip.CompositionId, clip.SourceIn, sourceOut = clip.SourceTime(clip.End), clip.SourceDuration,
                clip.LocalOffset, clip.LocalDuration, clip.Speed, clip.IncludeAudio, clip.ExtendSource,
                clip.Text, clip.Shape, clip.Transform, clip.ContentDisabled, componentStack = McpComponentTools.Stack(clip),
                clip.Box, clip.Mask, clip.Generator, clip.Effects, clip.Components, clip.Volume, clip.Muted, clip.FadeIn, clip.FadeOut,
                clip.RenderQueue, clip.QueueSourceId, clip.Focus, clip.Drivers, clip.StyleLink, clip.AnimationLink, clip.EffectsLink,
                clip.ImageOverrides, clip.TextOverrides, clip.PropertyOverrides, clip.FieldName,
                inputOverrides = clip.BlackboardInputs.Select(pair => new
                {
                    variableId = pair.Key, field = TimelineBlackboard.Key(pair.Key), value = McpPropertyRules.VariableValue(pair.Value)
                }).ToArray(),
                suspendedGenerators = clip.SuspendedGenerators ?? [],
                suspendedOverrides = McpComponentTools.Suspended(document, clip, targets),
                effectiveLock = TimelineProperties.IsLocked(sequence, track),
                transitions = track.Transitions.Where(t => t.LeftId == clip.Id || t.RightId == clip.Id).ToArray()
            };
        }
        throw new McpFailure("invalid_reference", "Unknown clipId on this timeline.", new { timelineId = id, clipId });
    }
}
