using NanoVideo.Core.Graph;
using NanoVideo.Core.Vfx;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

public static class VfxGraphs
{
    public static GraphAsset Create(string name)
    {
        var source = NodeCatalog.Create("VfxPoint", 30, 100);
        var emit = NodeCatalog.Create("VfxEmit", 280, 100);
        var initialize = NodeCatalog.Create("VfxInitialize", 540, 100);
        var motion = NodeCatalog.Create("VfxMotion", 800, 100);
        var draw = NodeCatalog.Create("VfxDraw", 1060, 100);
        var output = Subgraphs.Port(false, LanguageCatalog.Get("NodeKindOutput"), "Layer", 1320, 100);
        return new(Guid.NewGuid(), name, new([source, emit, initialize, motion, draw, output],
        [
            new(source.Id, "source", emit.Id, "source"),
            new(emit.Id, "spawn", initialize.Id, "spawn"),
            new(initialize.Id, "particles", motion.Id, "particles"),
            new(motion.Id, "particles", draw.Id, "particles"),
            new(draw.Id, "layer", output.Id, "value")
        ])) { Kind = GraphKind.Vfx };
    }

    public static VfxProgram Compile(GraphAsset asset, IReadOnlyList<GraphAsset> definitions)
    {
        var outputs = asset.Graph.Nodes.Where(n => n.Kind == "GraphOutput" && n.Ports is [{ Type: "Layer" }]).ToArray();
        if (asset.Kind != GraphKind.Vfx || outputs.Length != 1 ||
            outputs[0].Ports is not [{ Id: "value", Type: "Layer", IsOutput: false }])
        {
            throw new InvalidDataException(LanguageCatalog.Format("VfxInvalidOutput", asset.Name));
        }
        var sink = outputs[0];
        var source = EffectGraphs.TimelineBody(asset.Graph, sink.Id);
        var root = new NodeGraph(source.Nodes.Select(node => node.Kind switch
        {
            "GraphInput" => node with { Kind = "EffectInput" },
            "GraphOutput" => NodeCatalog.Create("Output", node.X, node.Y) with { Id = sink.Id },
            _ => node
        }).ToArray(), source.Connections.Select(c => c.To == sink.Id && c.Input == "value"
            ? c with { Input = "layer" } : c).ToArray());
        var graph = Subgraphs.Expand(root, definitions, asset);
        var flow = new FlowProgram<VfxSettings>(graph);
        if (flow.InputNode(sink, "layer")?.Kind != "VfxDraw")
        {
            throw new InvalidDataException(LanguageCatalog.Format("VfxInvalidOutput", asset.Name));
        }
        foreach (var node in flow.Nodes)
        {
            if (node.Kind is not ("Output" or "EffectInput" or "VectorRelay") && !VfxNodes.IsSupported(node.Kind))
            {
                throw new InvalidDataException(LanguageCatalog.Format("GraphUnknownNode", NodeLabels.Title(node)));
            }
            if (node.Kind == "EffectInput" && (node.Ports is not [{ Type: var type }] || !asset.SupportsTimelineInput(type)))
            {
                throw new InvalidDataException(LanguageCatalog.Format("PipelineInvalidInterface", NodeLabels.Title(node)));
            }
            foreach (var input in node.Ports.Where(port => !port.IsOutput &&
                         port.Type is "VfxSource" or "VfxSpawn" or "VfxParticles" or "Notes"))
            {
                if (flow.InputNode(node, input.Id) is null)
                {
                    throw new InvalidDataException(LanguageCatalog.Format("VfxStageMissing",
                        NodeLabels.Title(node), NodeLabels.Port(node, input)));
                }
            }
        }
        return new(graph, flow);
    }
}
