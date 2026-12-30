using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Studio;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpEditBatch
{
    private ProjectDocument EditShared(ProjectDocument document, McpEditArguments input, int operationIndex)
    {
        if (input.Has("instancePath") || new[] { "assetId", "value", "text" }.Count(input.Has) != 1)
        {
            throw McpInputs.Invalid("value");
        }
        const string OP = "property_set";
        var id = input.Id("objectId");
        var raw = input.Text("field");
        var key = McpPropertyRules.FieldKey(raw);
        affected.Add(id);
        if (input.Has("graphId"))
        {
            var graph = McpGraphTools.Definition(document, input.Id("graphId"), true);
            if (!input.Has("assetId") || !graph.Graph.Nodes.Any(n => n.Id == id))
            {
                throw Missing("nodeId", id);
            }
            changedGraphs[graph.Id] = operationIndex;
            affected.Add(graph.Id);
            affected.UnionWith(ProjectReferences.Sequences(document).SelectMany(ProjectReferences.Effects)
                .Where(effect => effect.GraphId == graph.Id).Select(effect => effect.Id));
            return EditReference(document, input, OP, raw, null);
        }
        var resource = document.Resources.SingleOrDefault(r => r.Id == id && !r.Missing &&
            r.Extension is ".nvstyle" or ".nvmat") ?? throw Missing("objectId", id);
        var instances = McpPropertyRules.Consumers(document, resource, key).Distinct().Order().ToArray();
        affected.UnionWith(instances);
        if (input.Has("assetId"))
        {
            return EditReference(document, input, OP, raw, null);
        }
        if (raw != key)
        {
            throw McpInputs.Invalid("field");
        }
        results.Add(new { op = OP, objectId = id, field = key, mode = "shared", instances });
        if (resource.Extension == ".nvmat")
        {
            return StudioController.SetMaterialValue(document, id, key, input.Value("value"), null);
        }
        var field = McpPropertyRules.StyleFields(document, resource).FirstOrDefault(f => f.Address.Target.Property == key)
            ?? throw McpInputs.Invalid("field");
        var text = TextStyles.Apply(new(""), McpPropertyRules.SharedStyle(resource));
        var clip = new Clip(id, resource.Name, ClipKind.Text, 0, 1) { Text = text };
        var updated = CompositionProperties.ApplyValue(document, clip, ValueEdit(field, input));
        if (key == nameof(TextStyle.FaceIndex))
        {
            call.Studio.RequireFontFace(document, updated.Text!.FontAssetId, updated.Text.FaceIndex);
        }
        var next = new TextStyleAsset(id, TextStyles.Snapshot(updated.Text!));
        if (next.Style == TextStyles.Snapshot(text))
        {
            return document;
        }
        return document with
        {
            Resources = document.Resources.Select(r => r.Id == id
                ? r with { Source = JsonSerializer.Serialize(next, new JsonSerializerOptions { WriteIndented = true }) } : r).ToArray()
        };
    }
}
