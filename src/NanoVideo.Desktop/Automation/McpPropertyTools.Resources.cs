using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;
using static NanoVideo.Desktop.Automation.McpPropertyRules;

namespace NanoVideo.Desktop.Automation;

internal static partial class McpPropertyTools
{
    private static IEnumerable<string> References(StudioController studio, McpPropertyTarget target)
    {
        if (target.Outer is not null)
        {
            yield break;
        }
        if (target.Component is { } component)
        {
            yield return nameof(ScriptComponent.ScriptId);
            foreach (var port in studio.ComponentDescriptor(component.ScriptId).ExpandInputs(component).Where(p => p.Type == "Object"))
            {
                yield return "Objects." + port.Id;
            }
        }
        else if (target.Effect is { } effect)
        {
            if (ComponentCatalog.Get(effect.Role).Graph.HasValue &&
                (effect.Material is null || effect.Role == EffectRole.VisualEffect))
            {
                yield return nameof(EffectInstance.GraphId);
            }
            if (effect.Material is not null || effect.Role is EffectRole.ContentMaterial or EffectRole.VisualEffect or EffectRole.MaterialEffect)
            {
                yield return nameof(MaterialInstance.MaterialId);
            }
        }
        else if (target.Clip is { } clip)
        {
            if (ComponentCatalog.Get(EffectRole.ContentMaterial).Compatible(clip.Kind))
            {
                yield return nameof(Clip.ContentMaterial);
            }
            if (clip.Text is not null)
            {
                yield return nameof(TextLayer.StyleId);
            }
            else if (clip.CompositionId is not null)
            {
                yield return nameof(Clip.CompositionId);
            }
        }
    }

    private static object DescribeAsset(StudioController studio, ProjectDocument document, Guid id, string field,
        McpPropertyTarget? target = null, Guid? graphId = null, Guid[]? affectedIds = null)
    {
        var source = Reference(studio, document, id, field, target, graphId);
        var key = FieldKey(field);
        var reason = source.Locked ? "track_locked" : LockedReason(target, key);
        return new
        {
            objectId = id, graphId, instancePath = target?.InstancePath, field, type = "asset", source.AssetId, source.AcceptedTypes,
            boundVariableId = target?.BoundVariable(key),
            source.RequiresAudio, source.TimelineSourceKind, source.CanClear, source.InheritedFrom, source.IsOverride, source.IsInherited,
            writable = reason is null, canOverride = reason is null && source.InheritedFrom.HasValue, readOnlyReason = reason, affectedIds
        };
    }

    private static IEnumerable<object> Shared(StudioController studio, Guid id, string? filter, Guid? graphId)
    {
        var document = studio.Document;
        if (graphId is { } graph)
        {
            var definition = McpGraphTools.Definition(document, graph, true);
            var node = definition.Graph.Nodes.SingleOrDefault(n => n.Id == id)
                ?? throw new McpFailure("invalid_reference", "Unknown node.", new { graphId, objectId = id });
            var field = node.Kind switch
            {
                "Midi" or "Audio" or "Image" => "AssetId",
                "GraphInput" when !node.Settings.ContainsKey("Role") &&
                    node.Ports.SingleOrDefault()?.Type is "Notes" or "Audio" or "Layer" => "AssetId",
                "LoadMaterial" => "MaterialId",
                "Subgraph" => "GraphId",
                "Shader" or "Draw" or "Code" => "ScriptId",
                _ => null
            };
            if (filter is not null && filter != field)
            {
                throw McpInputs.Invalid("field");
            }
            if (field is not null)
            {
                yield return DescribeAsset(studio, document, id, field, graphId: graph);
            }
            yield break;
        }
        var resource = document.Resources.FirstOrDefault(r => r.Id == id && !r.Missing &&
            r.Extension is ".nvmat" or ".nvstyle") ?? throw new McpFailure("invalid_reference",
                "Specify timelineId for an instance or an existing shared resource ID.", new { objectId = id });
        var found = false;
        Guid[] Instances(string name) => Consumers(document, resource, name).Distinct().Order().ToArray();
        if (resource.Extension == ".nvstyle")
        {
            foreach (var item in StyleFields(document, resource))
            {
                var field = item.Address.Target.Property;
                if (filter is not null && filter != field)
                {
                    continue;
                }
                found = true;
                if (item.ProjectFont)
                {
                    yield return DescribeAsset(studio, document, id, field, affectedIds: Instances(field));
                    continue;
                }
                var (minimum, maximum, unit) = Range(item);
                yield return new
                {
                    objectId = id, field, type = TypeName(item), minimum, maximum, unit, writable = true,
                    manual = item.Value is { } value ? Channels(value) : item.Text, affectedIds = Instances(field)
                };
            }
        }
        else
        {
            var (material, properties) = StudioController.MaterialFields(document, id);
            foreach (var field in Enumerable.Range(0, material.Passes.Length).Select(i => $"PassShader.{i}").Prepend("ShaderId"))
            {
                if (filter is null || filter == field)
                {
                    found = true;
                    yield return DescribeAsset(studio, document, id, field, affectedIds: Instances(field));
                }
            }
            foreach (var item in properties)
            {
                var field = item.IsTextureSlot ? "Textures." + item.Name : item.Name;
                if (filter is not null && filter != item.Name && filter != field)
                {
                    continue;
                }
                found = true;
                if (item.IsTextureSlot)
                {
                    yield return DescribeAsset(studio, document, id, field, affectedIds: Instances(item.Name));
                    continue;
                }
                var value = PropertyValue.From(material.Values.GetValueOrDefault(field, item.Defaults));
                yield return new
                {
                    objectId = id, field, item.Type, label = item.Title, item.Minimum, item.Maximum, writable = true,
                    manual = Channels(value), defaultValue = Channels(PropertyValue.From(item.Defaults)), affectedIds = Instances(field)
                };
            }
        }
        if (filter is not null && !found)
        {
            throw new McpFailure("invalid_reference", "Unknown or hidden resource property.", new { objectId = id, field = filter });
        }
    }
}
