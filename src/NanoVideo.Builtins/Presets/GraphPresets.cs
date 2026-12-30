using NanoVideo.Core;
using NanoVideo.Core.Graph;

namespace NanoVideo.Graph;

/// <summary>A shared resource lookup and localization entry point for reusable read-only graphs.</summary>
public static class GraphPresets
{
    private static readonly ModuleCatalog<Guid, GraphAsset> graphs = new(graph => graph.Id,
        ("Transitions", TransitionPresets.All), ("Vfx", VfxPresets.All));

    public static IReadOnlyList<GraphAsset> All => graphs.All;

    public static GraphAsset? Find(Guid id) => graphs.TryGet(id, out var graph) ? graph : null;

    public static string? NameId(GraphAsset graph) =>
        TransitionPresets.NameId(graph) ?? VfxPresets.NameId(graph);

    public static string? CategoryId(GraphAsset graph) =>
        TransitionPresets.CategoryId(graph) ?? VfxPresets.CategoryId(graph);

    public static string? PortId(GraphAsset graph, NodePort port) =>
        TransitionPresets.PortId(graph, port) ?? VfxPresets.PortId(graph, port);

    public static GraphAsset Localize(GraphAsset graph) => graph.Kind switch
    {
        GraphKind.Transition => TransitionPresets.Localize(graph),
        GraphKind.Vfx => VfxPresets.Localize(graph),
        _ => graph
    };
}
