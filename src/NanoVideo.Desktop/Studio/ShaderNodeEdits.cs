using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Studio;

internal static class ShaderNodeEdits
{
    internal static VisualNode Setting(VisualNode node, string key, string? text)
    {
        var value = string.IsNullOrWhiteSpace(text) ? null : text.Trim();
        if (node.Settings.GetValueOrDefault(key) == value)
        {
            return node;
        }
        var settings = new Dictionary<string, string>(node.Settings);
        if (value is null)
        {
            settings.Remove(key);
        }
        else
        {
            settings[key] = value;
        }
        return node with { Settings = settings };
    }

    internal static VisualNode Default(VisualNode node, PropertyValue value)
    {
        if (GraphInputDefaults.TryGet(node, out var current) && current == value)
        {
            return node;
        }
        var port = node.Ports.Single();
        return port.Type switch
        {
            "Number" => node with { Ports = [port with { DefaultValue = value.Scalar }] },
            "Vector2" => node with { Ports = [port with { VectorDefaultValue = value.Vector }] },
            "Vector3" or "Vector4" => Setting(node, "Default", GraphInputDefaults.Format(value)),
            _ => throw new InvalidDataException(UiLanguage.Get("PortInvalidDefault"))
        };
    }

    internal static VisualNode ChangeType(VisualNode node, string type)
    {
        if (node.Ports.Single().Type == type)
        {
            return node;
        }
        var port = ShaderGraphs.Port(node.Kind == "GraphInput", node.Label, type, node.X, node.Y);
        var settings = new Dictionary<string, string>(node.Settings);
        settings.Remove("Default");
        settings.Remove("Widget");
        return node with { Ports = port.Ports, AssetId = null, Settings = settings };
    }

    internal static VisualNode ExposeTexture(GraphAsset asset, VisualNode source)
    {
        if (asset.Kind != GraphKind.Shader || source.Kind is not ("ShaderTexture" or "ShaderTextureB"))
        {
            throw new InvalidOperationException(UiLanguage.Get("GraphInvalidInterface"));
        }
        var labels = GraphBlackboard.Inputs(asset.Graph).Select(node => node.Label).ToHashSet();
        var label = NodeLabels.Title(source);
        for (var suffix = 2; labels.Contains(label); suffix++)
        {
            label = $"{NodeLabels.Title(source)} {suffix}";
        }
        var property = ShaderGraphs.Property(label, "Texture2D", source.X, source.Y);
        return source with { Kind = property.Kind, Label = label, Ports = property.Ports, Settings = [], AssetId = null };
    }

    internal static ProjectDocument Replace(ProjectDocument document, GraphAsset asset, VisualNode before, VisualNode next)
    {
        if (next == before || next with { Ports = before.Ports, Settings = before.Settings } == before &&
            next.Ports.SequenceEqual(before.Ports) && next.Settings.Count == before.Settings.Count &&
            next.Settings.All(pair => before.Settings.GetValueOrDefault(pair.Key) == pair.Value))
        {
            return document;
        }
        var graph = asset.Graph;
        if (next.Kind is "GraphInput" or "GraphOutput")
        {
            if (next.Label != before.Label && graph.Nodes.Any(n => n.Id != next.Id &&
                n.Kind == next.Kind && n.Label == next.Label))
            {
                throw new InvalidDataException(UiLanguage.Format("BlackboardDuplicateName", next.Label));
            }
            if (before.Kind == next.Kind && before.Ports[0].Type != next.Ports[0].Type)
            {
                var ids = graph.Nodes.Where(n => n.Id == before.Id || n.BlackboardInputId == before.Id)
                    .Select(n => n.Id).ToHashSet();
                if (graph.Connections.Any(edge => ids.Contains(edge.From) || ids.Contains(edge.To)))
                {
                    throw new InvalidOperationException(UiLanguage.Format("BlackboardInUse", before.Label));
                }
            }
        }
        if (before.Kind is "ShaderTexture" or "ShaderTextureB" && next.Kind == "GraphInput")
        {
            graph = graph with
            {
                Connections = graph.Connections.Select(edge => edge.From == before.Id && edge.Output == "texture"
                    ? edge with { Output = "value" } : edge).ToArray()
            };
        }
        if (next.Kind == "ShaderFunction")
        {
            var ports = NodeInputs.Endpoints(next).Select(p => (p.Id, p.Type, p.IsOutput)).ToHashSet();
            foreach (var port in NodeInputs.Endpoints(before))
            {
                if (!ports.Contains((port.Id, port.Type, port.IsOutput)) && graph.Connections.Any(edge => port.IsOutput
                    ? edge.From == before.Id && edge.Output == port.Id : edge.To == before.Id && edge.Input == port.Id))
                {
                    throw new InvalidOperationException(UiLanguage.Get("InspectorPortsMismatch"));
                }
            }
        }
        var nodes = graph.Nodes.Select(n => n.Id == before.Id ? next : n).ToArray();
        var renamed = next.Kind switch
        {
            "GraphInput" => before.Settings.GetValueOrDefault("Name") != next.Settings.GetValueOrDefault("Name"),
            "ShaderCompute" or "ShaderComputeBuffer" => ShaderGraphs.ResourceName(before) != ShaderGraphs.ResourceName(next),
            _ => false
        };
        if (renamed)
        {
            var name = ShaderGraphs.ValidatePropertyName(next);
            if (nodes.Any(n => n.Id != next.Id && (n.Kind switch
            {
                "GraphInput" => ShaderGraphs.UniformName(n) == name,
                "ShaderCompute" or "ShaderComputeBuffer" => ShaderGraphs.ResourceName(n) == name,
                _ => false
            })))
            {
                throw new InvalidDataException(UiLanguage.Format("ShaderGraphProperty", name));
            }
            // Previous-frame reads bind by resource name. Undo them together with resets and renames.
            if (next.Kind is "ShaderCompute" or "ShaderComputeBuffer")
            {
                var old = ShaderGraphs.ResourceName(before);
                var reader = next.Kind == "ShaderCompute" ? "ShaderHistory" : "ShaderBufferHistory";
                for (var i = 0; i < nodes.Length; i++)
                {
                    if (nodes[i].Kind == reader && nodes[i].Settings.GetValueOrDefault("Resource") == old)
                    {
                        nodes[i] = Setting(nodes[i], "Resource", name);
                    }
                }
            }
        }
        return GraphEdits.Replace(document, asset.Id, graph with { Nodes = nodes });
    }
}
