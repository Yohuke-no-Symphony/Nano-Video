using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

/// <summary>Property and event graphs share a dataflow compiler and expose stable IDs for timeline drivers.</summary>
public static class LogicGraphs
{
    public static IReadOnlyList<string> Types { get; } = ["Number", "Vector2", "Vector3", "Vector4"];
    public static IReadOnlyList<string> Channels { get; } = ["CombineVector3", "SplitVector3", "CombineColor", "SplitColor"];

    public static int Width(string type) => type switch
    {
        "Number" => 1,
        "Vector2" => 2,
        "Vector3" => 3,
        "Vector4" => 4,
        _ => throw new ArgumentException(LanguageCatalog.Get("GraphInvalidInterface"), nameof(type))
    };
    public static IReadOnlyList<string> Events { get; } = ["OnClipEnter", "OnBeat", "OnMarker", "SetProperty", "Emit"];

    public static bool IsSupported(GraphKind mode, string kind) =>
        kind is "GraphInput" or "GraphOutput" or "BlackboardRead" or "Subgraph" or "Time" or "Chapter" or
            "Number" or "Map" or "CombineVector2" or "SplitVector2" or "Math" or "Compare" or "Branch" or
            "Beat" or "Pulse" or "Oscillator" or "Remap" or "SetVariable" or "GetVariable" or "LoopInput" or "For"
        || Channels.Contains(kind) || mode == GraphKind.Script && Events.Contains(kind);

    public static GraphAsset Create(GraphKind kind, string name)
    {
        var output = Subgraphs.Port(false, LanguageCatalog.Get("ScriptValueOutput"), "Number", 590, 110);
        var input = Subgraphs.Port(true, LanguageCatalog.Get("SequenceValue"), "Number", 20, 220, 1);
        if (kind == GraphKind.Property)
        {
            return new(Guid.NewGuid(), name, new([input, output],
                [new(input.Id, "value", output.Id, "value")])) { Kind = kind };
        }
        if (kind != GraphKind.Script)
        {
            throw new ArgumentOutOfRangeException(nameof(kind));
        }
        var enter = NodeCatalog.Create("OnClipEnter", 20, 30);
        var emit = NodeCatalog.Create("Emit", 300, 110);
        return new(Guid.NewGuid(), name, new([enter, input, emit, output],
        [
            new(enter.Id, "value", emit.Id, "trigger"),
            new(input.Id, "value", emit.Id, "count"),
            new(emit.Id, "value", output.Id, "value")
        ])) { Kind = kind };
    }

    public static LogicProgram Compile(GraphAsset graph, IReadOnlyList<GraphAsset> definitions)
    {
        var outputs = Subgraphs.Ports(graph).Where(port => port.IsOutput).ToArray();
        if (graph.Kind is not (GraphKind.Property or GraphKind.Script) || outputs.Length == 0 ||
            graph.Graph.Nodes.Any(n => n.Kind is "GraphInput" or "GraphOutput" && !Types.Contains(n.Ports[0].Type)))
        {
            throw new InvalidDataException(LanguageCatalog.Format("ScriptGraphInvalid", graph.Name));
        }
        var root = graph.Graph with
        {
            Nodes = graph.Graph.Nodes.Select(node => node.Kind switch
            {
                "GraphInput" => node with { Kind = "EffectInput" },
                "GraphOutput" => node with { Kind = "LogicOutput" },
                _ => node
            }).ToArray()
        };
        var expanded = Subgraphs.Expand(root, definitions, graph);
        foreach (var node in expanded.Nodes)
        {
            if (node.Kind is not ("EffectInput" or "LogicOutput" or "VectorRelay") && !IsSupported(graph.Kind, node.Kind))
            {
                throw new InvalidDataException(LanguageCatalog.Format("GraphNodeNotSupported", NodeLabels.Title(node)));
            }
        }
        return new(expanded, outputs);
    }
}
