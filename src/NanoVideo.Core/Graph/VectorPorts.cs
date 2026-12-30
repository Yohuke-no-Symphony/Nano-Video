using NanoVideo.Localization;

namespace NanoVideo.Core.Graph;

public static class VectorPorts
{
    // Saved built-in component IDs identify both wires and manual values. Never pair script or user-defined ports by name.
    public static (string X, string Y) Components(string kind, string id) => (kind, id) switch
    {
        ("Transform" or "LayerProperties", "position") => ("x", "y"),
        ("Transform" or "LayerProperties", "scale") => ("scaleX", "scaleY"),
        ("Transform", "pivot") => ("pivotX", "pivotY"),
        ("LayerProperties", "anchor") => ("anchorX", "anchorY"),
        _ => (id + ".X", id + ".Y")
    };

    public static NodeGraph Upgrade(NodeGraph graph)
    {
        VisualNode[]? updated = null;
        for (var index = 0; index < graph.Nodes.Length; index++)
        {
            var node = graph.Nodes[index];
            if (node.Kind is not ("Transform" or "LayerProperties"))
            {
                continue;
            }

            var output = node.Kind == "LayerProperties";
            List<NodePort>? ports = null;
            void Merge(string id, string label)
            {
                var (x, y) = Components(node.Kind, id);
                if (!node.Ports.Any(p => p.IsOutput == output && p.Id == x && p.Type == "Number") ||
                    !node.Ports.Any(p => p.IsOutput == output && p.Id == y && p.Type == "Number"))
                {
                    return;
                }
                ports ??= [.. node.Ports];
                ports.RemoveAll(p => p.Id == y && p.IsOutput == output);
                var first = ports.FindIndex(p => p.Id == x && p.IsOutput == output);
                ports[first] = new(id, LanguageCatalog.DefaultText(label), "Vector2", output)
                {
                    VectorDefaultValue = !output && id == "scale" ? new(1, 1) : null
                };
            }

            Merge("position", "ChannelPosition");
            Merge("scale", "ChannelScale");
            Merge(output ? "anchor" : "pivot", output ? "ChannelAnchor" : "SequencePivot");
            if (ports is not null)
            {
                updated ??= [.. graph.Nodes];
                updated[index] = node with { Ports = [.. ports] };
            }
        }
        return updated is null ? graph : graph with { Nodes = updated };
    }
}
