using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpEditBatch
{
    private ProjectDocument EditHost(ProjectDocument document, McpEditArguments input, string op)
    {
        var sequence = document.Sequence;
        var host = input.Id("hostId");
        var track = sequence.Tracks.FirstOrDefault(t => t.Id == host || t.Clips.Any(c => c.Id == host))
            ?? throw Missing("hostId", host);
        var clip = track.Clips.FirstOrDefault(c => c.Id == host);
        if (TimelineProperties.IsLocked(sequence, track))
        {
            throw new McpFailure("track_locked", "The host or its parent is locked.", new { hostId = host, trackId = track.Id });
        }
        var legacy = op.StartsWith("effect_", StringComparison.Ordinal);
        var attach = op is "component_attach" or "effect_attach";
        var field = legacy ? "effectId" : "componentId";
        var id = attach ? Register(input, Guid.NewGuid()) : input.Id(field);
        var effects = clip?.Effects ?? track.Effects;
        var scripts = clip?.Components ?? track.Components;
        var rules = call.Studio.ScriptRules;
        if (attach)
        {
            if (input.Has("scriptId"))
            {
                if (input.Has("type") || input.Has("graphId") || input.Has("materialId"))
                {
                    throw McpInputs.Invalid("scriptId");
                }
                var schema = call.Studio.ComponentDescriptor(input.Id("scriptId"));
                sequence = rules.Attach(sequence, host, new(id, schema.ScriptId));
            }
            else
            {
                var effect = NewEffect(document, input, id, track, clip, legacy);
                sequence = clip is null
                    ? TimelineProperties.ChangeEffects(sequence, host, list => [.. list, effect])
                    : ClipComponents.Attach(sequence, host, effect);
            }
        }
        else if (!legacy && scripts.Any(script => script.Id == id))
        {
            sequence = op switch
            {
                "component_set" when OnlyEnabled(input) => rules.Enable(sequence, host, id, input.Flag("enabled")),
                "component_reorder" => ComponentEdits.Reorder(sequence, host, id, input.Id("destinationId")),
                "component_remove" => rules.Remove(sequence, host, id),
                "component_rebind" when input.Has("scriptId") && !input.Has("graphId") && !input.Has("materialId") =>
                    call.Studio.SetReference(document, id, nameof(ScriptComponent.ScriptId), input.Id("scriptId")).Sequence,
                "component_rebind" when !input.Has("graphId") && !input.Has("materialId") =>
                    rules.Enable(sequence, host, id, true),
                _ => throw McpInputs.Invalid("componentId")
            };
        }
        else if (op == "component_set" && clip?.Id == id && clip.ComponentStack.Content is not null && OnlyEnabled(input))
        {
            sequence = TimelineProperties.ChangeClip(sequence, host, c => c with { ContentDisabled = !input.Flag("enabled") });
        }
        else if (effects.SingleOrDefault(e => e.Id == id) is { } effect)
        {
            switch (op)
            {
                case "component_set":
                    sequence = ConfigureComponent(document, input, host, effect);
                    break;
                case "component_rebind":
                    sequence = RebindComponent(document, input, host, effect);
                    break;
                case "component_reorder":
                case "effect_reorder":
                    var destination = input.Id("destinationId");
                    if (!effects.Any(e => e.Id == destination))
                    {
                        throw Missing("destinationId", destination);
                    }
                    sequence = TimelineProperties.ReorderEffect(sequence, host, id, destination);
                    break;
                default:
                    sequence = ClipComponents.Remove(sequence, host, id, rules);
                    break;
            }
        }
        else
        {
            throw Missing(field, id);
        }
        affected.Add(host);
        affected.Add(id);
        results.Add(legacy ? new { op, hostId = host, effectId = id } : new { op, hostId = host, componentId = id });
        return document with { Sequence = sequence };

        static bool OnlyEnabled(McpEditArguments input) =>
            input.Has("enabled") && !input.Has("start") && !input.Has("duration") && !input.Has("local");
    }

    private static EffectInstance NewEffect(ProjectDocument document, McpEditArguments input, Guid id, Track track,
        Clip? clip, bool legacy)
    {
        var graph = input.Has("graphId") ? McpGraphTools.Definition(document, input.Id("graphId")) : null;
        if (legacy && input.Has("graphId") == input.Has("materialId"))
        {
            throw McpInputs.Invalid("graphId");
        }
        if (graph?.Kind is GraphKind.Subgraph or GraphKind.ShaderSubgraph or GraphKind.Generator ||
            graph?.Kind == GraphKind.Transition && !input.Has("type"))
        {
            throw McpInputs.Invalid("graphId");
        }
        var role = input.Has("type") ? input.Kind<EffectRole>("type") :
            graph is not null ? ComponentCatalog.RoleFor(graph.Kind) :
            legacy ? EffectRole.MaterialEffect : input.Has("materialId") ? EffectRole.ContentMaterial : throw McpInputs.Invalid("type");
        var descriptor = ComponentCatalog.Get(role);
        if (clip is null && (track.Kind != TrackKind.Group || role is not (EffectRole.Graph or EffectRole.MaterialEffect)) ||
            clip is { HasPicture: false } && legacy && role is EffectRole.Graph or EffectRole.MaterialEffect ||
            graph?.Definition is not null && (clip is null || !clip.HasPicture || clip.EffectsLink.HasValue))
        {
            throw McpInputs.Invalid("hostId");
        }
        if (graph is not null && descriptor.Graph != graph.Kind)
        {
            throw McpInputs.Invalid("graphId");
        }
        var effect = graph is { Kind: GraphKind.Filter }
            ? LayerEffectApplication.Create(document, graph) with { Id = id } : descriptor.Create(id, graph?.Id ?? Guid.Empty);
        if (input.Has("materialId"))
        {
            if (role is not (EffectRole.ContentMaterial or EffectRole.VisualEffect or EffectRole.MaterialEffect))
            {
                throw McpInputs.Invalid("materialId");
            }
            var material = StudioController.MaterialFields(document, input.Id("materialId")).Material;
            effect = effect with { Material = new(material.Id) };
        }
        return effect;
    }

    private static TimelineSequence ConfigureComponent(ProjectDocument document, McpEditArguments input, Guid host,
        EffectInstance effect)
    {
        if (!input.Has("enabled") && !input.Has("local") && !input.Has("start") && !input.Has("duration"))
        {
            throw McpInputs.Invalid("enabled");
        }
        if (effect.Role is EffectRole.Entrance or EffectRole.Exit && input.Has("start"))
        {
            throw McpInputs.Invalid("start");
        }
        var sequence = document.Sequence;
        var enabled = input.Flag("enabled", effect.Enabled);
        if (enabled && effect.MissingDependency)
        {
            sequence = ClipComponents.Rebind(sequence, host, effect.Id);
        }
        if (input.Has("local"))
        {
            sequence = ClipComponents.SetSpace(sequence, effect.Id, input.Flag("local"));
        }
        return TimelineProperties.ChangeEffect(sequence, effect.Id, item => item with
        {
            Enabled = enabled,
            Start = input.Has("start") ? input.Time("start", document.FrameRate, 0) : item.Start,
            Duration = input.Has("duration") ? input.Time("duration", document.FrameRate, 0) : item.Duration
        });
    }

    private TimelineSequence RebindComponent(ProjectDocument document, McpEditArguments input, Guid host, EffectInstance effect)
    {
        if (input.Has("scriptId"))
        {
            throw McpInputs.Invalid("scriptId");
        }
        if (input.Has("graphId"))
        {
            document = call.Studio.SetReference(document, effect.Id, nameof(EffectInstance.GraphId), input.MaybeId("graphId"));
        }
        if (input.Has("materialId"))
        {
            document = call.Studio.SetReference(document, effect.Id, nameof(MaterialInstance.MaterialId), input.MaybeId("materialId"));
        }
        return effect.MissingDependency || !input.Has("graphId") && !input.Has("materialId")
            ? ClipComponents.Rebind(document.Sequence, host, effect.Id) : document.Sequence;
    }
}
