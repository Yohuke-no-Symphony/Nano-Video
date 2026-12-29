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
        affected.Add(host);
        if (op is "component_attach" or "component_remove")
        {
            var id = op == "component_attach" ? Register(input, Guid.NewGuid()) : input.Id("componentId");
            if (op == "component_attach")
            {
                var schema = call.Studio.ComponentDescriptor(input.Id("scriptId"));
                sequence = ComponentEdits.Attach(sequence, host, new(id, schema.ScriptId));
            }
            else
            {
                sequence = ComponentEdits.Remove(sequence, host, id);
            }
            affected.Add(id);
            results.Add(new { op, hostId = host, componentId = id });
            return document with { Sequence = sequence };
        }
        var effects = clip?.Effects ?? track.Effects;
        var effectId = op == "effect_attach" ? Register(input, Guid.NewGuid()) : input.Id("effectId");
        if (op == "effect_attach")
        {
            if (clip is null ? track.Kind != TrackKind.Group : !clip.HasPicture)
            {
                throw McpInputs.Invalid("hostId");
            }
            if (input.Has("graphId") == input.Has("materialId"))
            {
                throw McpInputs.Invalid("graphId");
            }
            EffectInstance effect;
            if (input.Has("materialId"))
            {
                var material = StudioController.MaterialFields(document, input.Id("materialId")).Material;
                effect = new(effectId, Guid.Empty) { Material = new(material.Id) };
            }
            else
            {
                var graph = RequireGraph(document, input.Id("graphId"), GraphKind.Filter);
                if (graph.Definition is not null && (clip is null || clip.EffectsLink.HasValue))
                {
                    throw McpInputs.Invalid("hostId");
                }
                effect = LayerEffectApplication.Create(document, graph) with { Id = effectId };
            }
            sequence = TimelineProperties.ChangeEffects(sequence, host, list => [.. list, effect]);
        }
        else if (!effects.Any(e => e.Id == effectId))
        {
            throw Missing("effectId", effectId);
        }
        else if (op == "effect_reorder")
        {
            var destination = input.Id("destinationId");
            if (!effects.Any(e => e.Id == destination))
            {
                throw Missing("destinationId", destination);
            }
            sequence = TimelineProperties.ReorderEffect(sequence, host, effectId, destination);
        }
        else
        {
            sequence = TimelineProperties.ChangeEffects(sequence, host, list => list.Where(e => e.Id != effectId).ToArray());
        }
        affected.Add(effectId);
        results.Add(new { op, hostId = host, effectId });
        return document with { Sequence = sequence };
    }
}
