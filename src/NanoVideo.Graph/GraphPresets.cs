using NanoVideo.Core.Graph;

namespace NanoVideo.Graph;

/// <summary>所有可复用的只读图共用资源查找与本地化入口。</summary>
public static class GraphPresets
{
    public static IReadOnlyList<GraphAsset> All { get; } = [.. TransitionPresets.All, .. VfxPresets.All];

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
