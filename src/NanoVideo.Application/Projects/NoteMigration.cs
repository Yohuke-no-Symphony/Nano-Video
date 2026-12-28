using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal static class NoteMigration
{
    // 兼容旧节点标识。独立节点组、图文件和内嵌快照都会经过此入口。
    internal static T Upgrade<T>(T value) => value switch
    {
        ProjectDocument project => (T)(object)(project with { Graphs = project.Graphs.Select(UpgradeGraph).ToArray() }),
        GraphAsset asset => (T)(object)UpgradeGraph(asset),
        NodeGraph graph => (T)(object)UpgradeNodes(graph),
        _ => value
    };

    private static GraphAsset UpgradeGraph(GraphAsset asset) => asset with { Graph = UpgradeNodes(asset.Graph) };

    private static NodeGraph UpgradeNodes(NodeGraph graph)
    {
        if (!graph.Nodes.Any(n => n.Kind == "MarchBars"))
        {
            return graph;
        }

        return graph with
        {
            Nodes = graph.Nodes.Select(n => n.Kind != "MarchBars" ? n : n with
            {
                Kind = "GroupedBars",
                Label = n.Label == "NodeKindMarchBars" ? "NodeKindGroupedBars" : n.Label,
                GroupName = n.GroupName == "NodeKindMarchBars" ? "NodeKindGroupedBars" : n.GroupName
            }).ToArray()
        };
    }

    internal static ProjectDocument PreserveViewport(ProjectDocument document)
    {
        // 旧版按两个轴独立缩放。只有升级已有工程时才把这一行为存为显式设置。
        foreach (var node in document.Graphs.SelectMany(graph => graph.Graph.Nodes))
        {
            if (node.Kind is "Backdrop" or "Ring" or "Stage" or "GroupedBars" or "Lanes" or "MirrorSpectrum")
            {
                node.Settings.TryAdd("Viewport", "Stretch");
            }
        }
        return document;
    }

    internal static void PreserveAssignments(ProjectAsset[] assets)
    {
        // 原数组只记录素材和组序号，无法证明对应哪个实例。非空值按原引用往返，不参与分组。
        foreach (var asset in assets)
        {
            if (asset.ExtensionData is not { } data)
            {
                continue;
            }
            foreach (var name in new[] { "MarchGroups", "SuiteGroups" })
            {
                if (data.TryGetValue(name, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.Array &&
                    value.GetArrayLength() == 0)
                {
                    data.Remove(name);
                }
            }
        }
    }
}
