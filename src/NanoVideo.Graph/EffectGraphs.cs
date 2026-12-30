using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

public static class EffectGraphs
{
    public static GraphAsset Create(GraphKind kind, string name)
    {
        if (kind is GraphKind.Property or GraphKind.Script)
        {
            return LogicGraphs.Create(kind, name);
        }
        if (kind == GraphKind.Shader)
        {
            return ShaderGraphs.Create(name);
        }
        if (kind == GraphKind.ShaderSubgraph)
        {
            return ShaderGraphs.CreateSubgraph(name);
        }
        if (kind == GraphKind.Vfx)
        {
            return VfxGraphs.Create(name);
        }
        if (kind == GraphKind.Subgraph)
        {
            return Subgraphs.Create(name);
        }
        if (kind == GraphKind.Transition)
        {
            return Copy(TransitionPresets.All[0], name);
        }
        var source = kind == GraphKind.Filter
            ? Subgraphs.Port(true, LanguageCatalog.Get("GraphPictureInput"), "Layer", 40, 80) with
            {
                Settings = new() { ["Role"] = "A" }
            }
            : NodeCatalog.Create("Particles", 40, 80);
        var output = Subgraphs.Port(false, LanguageCatalog.Get("NodeKindOutput"), "Layer", 380, 80);
        return new(Guid.NewGuid(), name, new([source, output],
            [new(source.Id, kind == GraphKind.Filter ? "value" : "layer", output.Id, "value")])) { Kind = kind };
    }

    public static GraphAsset Copy(GraphAsset source, string name)
    {
        source = GraphPresets.Localize(source);
        var nodes = source.Graph.Nodes.Select(node => node with
        {
            Settings = new(node.Settings),
            Ports = [.. node.Ports],
            ScriptId = node.Kind == "Shader" ? Guid.NewGuid() : node.ScriptId
        }).ToArray();
        return new(Guid.NewGuid(), name, new(nodes, [.. source.Graph.Connections]))
        {
            Kind = source.Kind, Definition = source.Definition
        };
    }

    public static FlowProgram<TLayer> Compile<TLayer>(GraphAsset asset, IReadOnlyList<GraphAsset> definitions)
        where TLayer : class
    {
        var outputs = asset.Graph.Nodes.Where(n => n.Kind == "GraphOutput").ToArray();
        if (outputs.Length != 1 || outputs[0].Ports is not [{ Type: "Layer", IsOutput: false }])
        {
            throw new InvalidDataException(LanguageCatalog.Format("GraphEffectOutputCount", asset.Name));
        }
        var sink = outputs[0].Id;
        var root = new NodeGraph(asset.Graph.Nodes.Select(node => node.Kind switch
        {
            "GraphInput" => node with { Kind = "EffectInput" },
            "GraphOutput" => NodeCatalog.Create("Output", node.X, node.Y) with { Id = sink },
            _ => node
        }).ToArray(), asset.Graph.Connections.Select(c => c.To == sink && c.Input == "value"
            ? c with { Input = "layer" } : c).ToArray());
        return new(Subgraphs.Expand(root, definitions));
    }
}
