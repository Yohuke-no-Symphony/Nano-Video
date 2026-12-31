using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using NanoVideo.Graph;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpEditBatch
{
    private ProjectDocument EditProperty(ProjectDocument document, McpEditArguments input, string op, int operationIndex)
    {
        var mode = input.Optional("mode") ?? "override";
        if (mode is not ("override" or "inherit" or "shared"))
        {
            throw McpInputs.Invalid("mode");
        }
        if (timelineId is null || mode == "shared" || input.Has("graphId") && op == "property_set")
        {
            return timelineId is null && op == "property_set" && mode == "shared"
                ? EditShared(document, input, operationIndex) : throw Mixed();
        }
        if (op is "effect_attach" or "effect_remove" or "effect_reorder" or "component_attach" or "component_remove"
            or "component_set" or "component_reorder" or "component_rebind")
        {
            return EditHost(document, input, op);
        }
        var raw = input.Text("field");
        var key = McpPropertyRules.FieldKey(raw);
        var id = input.Id("objectId");
        var inherit = mode == "inherit";
        affected.Add(id);
        if (!input.Has("instancePath") && document.Sequence.Controllers.Any(c => c.Id == id))
        {
            if (op != "property_set" || !input.Has("assetId") || input.Has("value") || input.Has("text") || inherit)
            {
                throw McpInputs.Invalid("assetId");
            }
            return EditReference(document, input, op, raw, null);
        }
        var target = new McpPropertyTarget(document, input);
        target.CheckWritable();
        target.CheckUnbound(key);
        if (target.Outer is { } outer)
        {
            affected.Add(outer.Id);
        }
        if (TimelineBlackboard.TryGetId(key, out _) && target.Outer is not null)
        {
            throw new McpFailure("read_only", "Use the composition clip's own timeline to edit a public input.");
        }
        if (op is "key_set" or "key_move" or "key_remove")
        {
            return EditKey(target, input, op, key);
        }
        if (target.Effect is { } effect && target.Document.Graphs.FirstOrDefault(g => g.Id == effect.GraphId)?
            .Definition?.Ports.FirstOrDefault(p => p.Id.ToString("N") == key && p.Kind == LayerEffectPortKind.Music) is { } music)
        {
            if (target.Outer is not null || op != "binding_set" || inherit ||
                input.Data.EnumerateObject().Any(p => p.Name is not ("op" or "field" or "objectId" or "controllerId" or "mode")))
            {
                throw McpInputs.Invalid("controllerId");
            }
            var controllerId = input.Id("controllerId");
            if (!document.Sequence.Controllers.Any(c => c.Id == controllerId))
            {
                throw Missing("controllerId", controllerId);
            }
            results.Add(new { op, objectId = id, field = raw, controllerId, portId = music.Id });
            return document with
            {
                Sequence = TimelineProperties.ChangeEffect(document.Sequence, id, item => item.Bind(key, controllerId))
            };
        }
        if (op is "binding_set" or "binding_remove" && !input.Has("assetId") &&
            !raw.StartsWith("Bindings.", StringComparison.Ordinal) && !raw.StartsWith("Textures.", StringComparison.Ordinal))
        {
            return EditDriver(target, input, op, key);
        }
        if (op == "property_set" && new[] { "value", "text", "assetId" }.Count(input.Has) != (inherit ? 0 : 1))
        {
            throw McpInputs.Invalid("value");
        }
        if (TimelineBlackboard.TryGetId(key, out _))
        {
            if (op != "property_set" || raw != key || target.Field(call.Studio, key).Variable is not { } variable)
            {
                throw McpInputs.Invalid("field");
            }
            return SetVariableInput(target, input, variable, inherit);
        }
        if (input.Has("assetId") || raw != key || inherit && target.Fields(call.Studio)
            .Any(field => field.Address.Target.Property == key && (field.ProjectFont || field.AssetKind.HasValue)))
        {
            if (input.Has("value") || input.Has("text") || op == "binding_set" && (!input.Has("assetId") || inherit) ||
                op is "binding_set" or "binding_remove" && input.Data.EnumerateObject().Any(p =>
                    p.Name is not ("op" or "field" or "objectId" or "instancePath" or "mode" or "assetId")))
            {
                throw McpInputs.Invalid("assetId");
            }
            return EditReference(document, input, op, raw, target);
        }
        if (op == "property_set" && target.Component is { } script &&
            ComponentValues.Expand(call.Studio.ComponentDescriptor(script.ScriptId).Inputs, script.Fields, true)
                .FirstOrDefault(port => port.Id == key) is { Type: "String" or "Enum" or "Boolean" or "List" or "Series" } extra)
        {
            return SetScriptField(target, extra, input, inherit);
        }
        var field = target.Field(call.Studio, key);
        var edit = inherit ? new CompositionOverride(field.Address) : ValueEdit(field, input);
        if (key == nameof(TextStyle.FaceIndex) && target.Clip is { Text: { } title } && target.Clip.Id == id && edit.Value is { } face)
        {
            var resolved = TextStyles.Resolve(title, target.Document.Resources);
            call.Studio.RequireFontFace(target.Document, resolved.FontAssetId, face.Scalar);
        }
        if (target.Effect is not null && edit.Value is { } changed)
        {
            target.CheckEffectValue(key, changed);
        }
        results.Add(new { op, objectId = id, field = key, mode, target.InstancePath });
        if (target.Outer is not null)
        {
            if (target.IsMaterial(key) && target.Effect?.Material is { } nestedMaterial && edit.Value is { } number)
            {
                StudioController.SetMaterialValue(target.Document, nestedMaterial.MaterialId, key, number, id);
            }
            return target.Override(key, local => local.InheritValue() with { Value = edit.Value, Text = edit.Text });
        }
        if (target.Component is { } component)
        {
            if (edit.Value is { } componentValue)
            {
                CheckComponentValue(target, key, componentValue);
            }
            return document with
            {
                Sequence = ComponentEdits.Change(document.Sequence, target.Clip?.Id ?? target.Track.Id, id, item =>
                {
                    if (edit.Value is { } value)
                    {
                        return ComponentEdits.SetParameter(item, key, value, null);
                    }
                    var parameters = new Dictionary<string, PropertyValue>(component.Parameters);
                    parameters.Remove(key);
                    return item with { Parameters = parameters };
                })
            };
        }
        if (target.IsMaterial(key) && target.Effect?.Material is { } material)
        {
            return StudioController.SetMaterialValue(document, material.MaterialId, key, edit.Value, id);
        }
        if (target.Effect is not null)
        {
            if (target.Parameter(key) is { } parameter)
            {
                var value = edit.Value ?? parameter.Default;
                return document with
                {
                    Sequence = TimelineProperties.ChangeEffect(document.Sequence, id, effect =>
                        value.Count == 1 ? effect with { Parameters = new(effect.Parameters) { [key] = value.Scalar } } :
                        effect with { VectorParameters = new(effect.VectorParameters) { [key] = value.Vector } })
                };
            }
            if (!Guid.TryParse(key, out var port))
            {
                throw McpInputs.Invalid("field");
            }
            var graph = McpGraphTools.Definition(document, target.Effect.GraphId);
            return document with
            {
                Sequence = TimelineProperties.ChangeEffect(document.Sequence, id, effect => edit.Value is { } value ?
                    EffectInputs.SetValue(graph, effect, port, value) : EffectInputs.RestoreDefault(graph, effect, port))
            };
        }
        if (inherit)
        {
            return RestoreStyleField(target, key);
        }
        return document with
        {
            Sequence = target.Clip is null
                ? TimelineProperties.ChangeTrack(document.Sequence, id, track => CompositionProperties.ApplyValue(track, edit))
                : TimelineProperties.ChangeClip(document.Sequence, id, clip => CompositionProperties.ApplyValue(document, clip, edit))
        };
    }

    private ProjectDocument EditReference(ProjectDocument document, McpEditArguments input, string op, string raw,
        McpPropertyTarget? target)
    {
        var id = input.Id("objectId");
        var graphId = input.MaybeId("graphId");
        var reference = McpPropertyRules.Reference(call.Studio, document, id, raw, target, graphId);
        var assetId = input.MaybeId("assetId");
        if (input.Optional("mode") == "inherit" && target?.Outer is null && reference.InheritedFrom is null)
        {
            throw McpInputs.Invalid("mode");
        }
        try
        {
            var updated = call.Studio.SetReference(document, reference.ObjectId, reference.Field, assetId, reference.Address, graphId);
            var effective = McpPropertyRules.Reference(call.Studio, updated, id, raw, target, graphId);
            results.Add(new
            {
                op, objectId = id, field = raw, effective.AssetId, effective.AcceptedTypes, effective.InheritedFrom,
                effective.IsOverride, effective.IsInherited
            });
            return updated;
        }
        catch (Exception error) when (error is InvalidOperationException or InvalidDataException or ArgumentException)
        {
            throw new McpFailure("invalid_reference", error.Message, new { objectId = id, field = raw, assetId, reference.AcceptedTypes });
        }
    }

    private static ProjectDocument RestoreStyleField(McpPropertyTarget target, string key)
    {
        if (target.Clip?.Text is not { StyleId: not null } text || typeof(TextStyle).GetProperty(key) is null)
        {
            throw McpInputs.Invalid("mode");
        }
        var restored = TextStyles.Revert(text, target.Root.Resources, [key]);
        if (restored == text)
        {
            return target.Root;
        }
        return target.Root with
        {
            Sequence = TimelineProperties.ChangeClip(target.Root.Sequence, target.ObjectId, clip =>
                clip with { Text = restored })
        };
    }

    private static CompositionOverride ValueEdit(CompositionField field, McpEditArguments input)
    {
        if (field.Text is not null && input.Has("text"))
        {
            return new(field.Address) { Text = input.String("text") };
        }
        if (field.Value.HasValue && input.Has("value"))
        {
            return new(field.Address) { Value = McpPropertyRules.CheckValue(field, input.Value("value")) };
        }
        throw McpInputs.Invalid("value");
    }

    private void CheckComponentValue(McpPropertyTarget target, string key, PropertyValue value)
    {
        var port = call.Studio.ComponentDescriptor(target.Component!.ScriptId).ExpandInputs(target.Component)
            .Single(port => port.Id == key);
        if (value.Count != port.ComponentDefault?.Count || Enumerable.Range(0, value.Count).Any(i =>
            value[i] < port.Minimum || value[i] > port.Maximum || port.Type == "Color" && value[i] is < 0 or > 1))
        {
            throw McpInputs.Invalid("value");
        }
    }
}
