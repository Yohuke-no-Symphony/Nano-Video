using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Automation;

internal static class McpComponentTools
{
    public static Task<object> ListAsync(McpCall call)
    {
        var args = new McpEditArguments(call.Args);
        var studio = call.Studio;
        var timeline = args.MaybeId("timelineId");
        var host = args.MaybeId("hostId");
        if (timeline.HasValue != host.HasValue)
        {
            throw McpInputs.Invalid(timeline is null ? "timelineId" : "hostId");
        }
        TimelineSequence? sequence = null;
        Track? track = null;
        Clip? clip = null;
        if (timeline.HasValue)
        {
            sequence = ProjectEditPlan.Select(studio.Document, timeline.Value).Sequence;
            track = sequence.Tracks.FirstOrDefault(t => t.Id == host || t.Clips.Any(c => c.Id == host))
                ?? throw new McpFailure("invalid_reference", "Unknown component host.", new { hostId = host });
            clip = track.Clips.FirstOrDefault(c => c.Id == host);
        }
        var locked = track is not null && TimelineProperties.IsLocked(sequence!, track);
        var rules = studio.ScriptRules;
        return Task.FromResult(call.Page(Types(), "types"));

        IEnumerable<object> Types()
        {
            if (track is null || clip is not null)
            {
                yield return new
                {
                    type = "Transform", name = UiLanguage.Get("SequenceTransform"), stage = ComponentStage.Transform,
                    required = true, disallowMultiple = true, canAttach = false, reason = "required", operation = "property_set"
                };
                foreach (var kind in Enum.GetValues<ClipKind>().Where(k => k != ClipKind.Empty))
                {
                    var type = ComponentCatalog.SourceName(kind);
                    var label = kind switch
                    {
                        ClipKind.Image => "AssetImages",
                        ClipKind.Video => "AssetVideos",
                        ClipKind.Audio => "AssetAudio",
                        ClipKind.Midi => "AssetMidi",
                        ClipKind.Effect => "GraphGenerator",
                        ClipKind.Composition => "InspectorComposition",
                        _ => "Layer" + kind
                    };
                    var occupied = clip?.ComponentStack.Content is not null;
                    yield return new
                    {
                        type, name = UiLanguage.Get(label), stage = ComponentStage.Content, disallowMultiple = true,
                        multiplicityGroup = nameof(ContentComponent), operation = "content_replace", kind = type.ToLowerInvariant(),
                        canAttach = !locked && !occupied, canReplace = !locked,
                        reason = locked ? "track_locked" : occupied ? "content_occupied" : null
                    };
                }
                var conflict = clip is { HasPicture: false } || clip?.Mask is not null;
                yield return new
                {
                    type = "Mask", name = UiLanguage.Get("LayerMaskOn"), stage = ComponentStage.Mask, operation = "mask_set",
                    disallowMultiple = true, canAttach = !locked && !conflict,
                    reason = locked ? "track_locked" : conflict ? "component_conflict" : null
                };
            }
            foreach (var descriptor in ComponentCatalog.All)
            {
                var available = clip is not null ? descriptor.CanAttach(clip) : track is null || descriptor.CanAttach(track);
                yield return new
                {
                    type = descriptor.Role.ToString(), name = UiLanguage.Get(descriptor.LabelId), operation = "component_attach",
                    descriptor.Stage, graphKind = descriptor.Graph, disallowMultiple = descriptor.DisallowMultiple,
                    descriptor.Requires, descriptor.CanChangeSpace, canAttach = !locked && available,
                    reason = locked ? "track_locked" : available ? null : "component_conflict",
                    parameters = descriptor.Parameters.Select(parameter => new
                    {
                        field = parameter.Key, label = UiLanguage.Get(parameter.LabelId),
                        defaultValue = McpPropertyRules.Channels(parameter.Default), parameter.Minimum, parameter.Maximum
                    })
                };
            }
            foreach (var schema in studio.CurrentComponents.OrderBy(type => type.MenuPath, StringComparer.Ordinal))
            {
                var reason = locked ? "track_locked" : host is null ? null :
                    rules.AttachmentError(sequence!, host.Value, schema.ScriptId);
                try
                {
                    _ = studio.ComponentDescriptor(schema.ScriptId);
                }
                catch (InvalidOperationException)
                {
                    reason = "script_unavailable";
                }
                yield return new
                {
                    type = "ScriptComponent", operation = "component_attach", schema.ScriptId, schema.MenuPath, schema.TypeName, schema.BaseTypes,
                    schema.DisallowMultiple, schema.MultiplicityGroup, schema.RequiredTypes, schema.CustomEditorType,
                    schema.SimulationRate, schema.IsStateful, schema.Ports, canAttach = reason is null, reason
                };
            }
        }
    }

    public static IEnumerable<object> Suspended(ProjectDocument document, Clip clip, CompositionField[]? targets)
    {
        foreach (var saved in clip.SuspendedOverrides ?? [])
        {
            var edit = saved.Edit;
            var address = edit.Address;
            var compatible = targets?.Where(field => !saved.IsInput &&
                StudioController.AcceptsOverride(document, field, edit)).ToArray();
            yield return new
            {
                overrideId = edit.Id, saved.CompositionId, saved.Legacy, saved.IsInput, saved.ParentVariableId,
                saved.InputBakes, edit, objectId = saved.IsInput ? clip.Id : address.Target.ObjectId,
                variableId = saved.IsInput ? address.Target.ObjectId : (Guid?)null,
                field = address.Target.Property, instancePath = saved.IsInput ? [] : Path(address),
                canRestore = compatible?.Any(field => saved.CompositionId == clip.CompositionId && field.Address == address),
                compatibleTargets = compatible?.Select(field => new
                {
                    field.Owner, field.Label, field.Address.Target.ObjectId, field = field.Address.Target.Property,
                    instancePath = Path(field.Address)
                })
            };
        }

        Guid[] Path(CompositionAddress address) => [clip.Id, .. address.InstancePath];
    }

    public static IEnumerable<object> Stack(Clip clip)
    {
        foreach (var item in clip.MountedComponents)
        {
            yield return item switch
            {
                ClipTransform => new { type = "Transform", stage = ComponentStage.Transform, objectId = clip.Id, required = true },
                ContentComponent source => new
                {
                    type = ComponentCatalog.SourceName(source.Kind), stage = ComponentStage.Content,
                    componentId = clip.Id, source.Enabled, source.AssetId
                },
                LayerMask mask => new { type = "Mask", stage = ComponentStage.Mask, objectId = clip.Id, enabled = !mask.Disabled },
                EffectInstance effect => new
                {
                    type = effect.Role.ToString(), effect.Stage, componentId = effect.Id, effect.Enabled,
                    effect.GraphId, materialId = effect.Material?.MaterialId, effect.MissingDependency, effect.Local
                },
                ScriptComponent component => new
                {
                    type = "ScriptComponent", stage = ComponentStage.Properties, componentId = component.Id,
                    component.ScriptId, component.Enabled, component.MissingDependency
                },
                _ => throw new InvalidOperationException(item.GetType().Name)
            };
        }
    }
}
