using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Projects;

public static class ScriptAssets
{
    /// <summary>把旧工程或外部剪贴板里的内嵌脚本提升为工程资产；已存在的资产始终优先于节点快照。</summary>
    public static ProjectDocument Normalize(ProjectDocument doc)
    {
        if (doc.Scripts is null)
        {
            throw new InvalidDataException("脚本资产表缺失。");
        }
        var scripts = new Dictionary<Guid, ScriptAsset>();
        foreach (var asset in doc.Scripts)
        {
            Validate(asset);
            if (!scripts.TryAdd(asset.Id, asset))
            {
                throw new InvalidDataException("脚本资产标识重复。");
            }
        }
        NodeGraph Bind(NodeGraph graph)
        {
            if (graph.Nodes is null || graph.Connections is null)
            {
                throw new InvalidDataException("节点图数据不完整。");
            }

            VisualNode[]? updated = null;
            for (var i = 0; i < graph.Nodes.Length; i++)
            {
                var node = graph.Nodes[i] ?? throw new InvalidDataException("节点信息缺失。");
                if (node.ScriptId is null && (node.Kind is not ("Code" or "Draw" or "Shader") ||
                    string.IsNullOrWhiteSpace(node.Source)))
                {
                    continue;
                }

                var id = node.ScriptId ?? node.Id;
                if (!scripts.TryGetValue(id, out var script))
                {
                    if (string.IsNullOrWhiteSpace(node.Source) || node.Ports is null)
                    {
                        throw new InvalidDataException($"「{node.Label}」缺少脚本资产和可恢复的源码。");
                    }
                    script = new(id, node.Kind, string.IsNullOrWhiteSpace(node.Label) ? node.Kind : node.Label,
                        node.Source, [.. node.Ports]);
                    Validate(script);
                    scripts.Add(id, script);
                }
                if (node.Kind != script.Kind)
                {
                    throw new InvalidDataException($"「{node.Label}」与脚本资产的类型不一致。");
                }
                if (node.ScriptId != id || node.Source != script.Source || node.Ports is null ||
                    !node.Ports.SequenceEqual(script.Ports))
                {
                    updated ??= [.. graph.Nodes];
                    updated[i] = node with { ScriptId = id, Source = script.Source, Ports = [.. script.Ports] };
                }
            }

            return updated is null ? graph : graph with { Nodes = updated };
        }
        var main = doc.Graph is null ? null : Bind(doc.Graph);
        if (main != doc.Graph)
        {
            doc = doc with { Graph = main };
        }
        for (var i = 0; i < doc.Graphs.Length; i++)
        {
            var item = doc.Graphs[i];
            var graph = Bind(item.Graph);
            if (graph != item.Graph)
            {
                var graphs = doc.Graphs.ToArray();
                graphs[i] = item with { Graph = graph };
                doc = doc with { Graphs = graphs };
            }
        }
        for (var i = 0; i < doc.Timelines.Length; i++)
        {
            var item = doc.Timelines[i];
            var bound = item.Id == doc.TimelineId ? main : item.Graph is { } graph ? Bind(graph) : null;
            if (bound != item.Graph)
            {
                var timelines = doc.Timelines.ToArray();
                timelines[i] = item with { Graph = bound };
                doc = doc with { Timelines = timelines };
            }
        }
        if (scripts.Count != doc.Scripts.Length)
        {
            doc = doc with { Scripts = scripts.Values.ToArray() };
        }
        return doc;
    }

    public static ProjectDocument Add(ProjectDocument doc, ScriptAsset asset, Guid folderId)
    {
        doc = Normalize(doc);
        Validate(asset);
        if (doc.Scripts.Any(item => item.Id == asset.Id))
        {
            throw new InvalidDataException("脚本资产标识已存在。");
        }
        var added = doc with { Scripts = [.. doc.Scripts, asset] };
        return AssetFolders.MoveScript(added, asset.Id, folderId);
    }

    public static ProjectDocument Update(ProjectDocument doc, ScriptAsset asset)
    {
        doc = Normalize(doc);
        Validate(asset);
        var previous = Find(doc, asset.Id);
        if (previous.Kind != asset.Kind)
        {
            throw new InvalidDataException("无法改变脚本资产类型。");
        }
        if (previous == asset)
        {
            return doc;
        }

        var graph = doc.Graph;
        if (graph is not null && graph.Nodes.Any(node => node.ScriptId == asset.Id))
        {
            var nodes = graph.Nodes.Select(node => node.ScriptId == asset.Id ? node with
            {
                Label = node.Label == previous.Label ? asset.Label : node.Label,
                Source = asset.Source,
                Ports = [.. asset.Ports]
            } : node).ToArray();
            graph = graph with { Nodes = nodes };
        }
        return Normalize(doc with
        {
            Graph = graph,
            Scripts = doc.Scripts.Select(item => item.Id == asset.Id ? asset : item).ToArray()
        });
    }

    public static ProjectDocument Delete(ProjectDocument doc, Guid id)
    {
        doc = Normalize(doc);
        var asset = Find(doc, id);
        if (doc.Graph?.Nodes.Any(node => node.ScriptId == id) == true ||
            doc.Graphs.Any(g => g.Graph.Nodes.Any(node => node.ScriptId == id)) ||
            doc.Timelines.Any(t => t.Id != doc.TimelineId && t.Graph?.Nodes.Any(node => node.ScriptId == id) == true))
        {
            throw new InvalidDataException($"「{asset.Label}」仍被节点引用，请先移除对应的节点。");
        }
        return doc with
        {
            Scripts = doc.Scripts.Where(item => item.Id != id).ToArray(),
            ScriptFolderIds = doc.ScriptFolderIds.Remove(id)
        };
    }

    internal static ScriptAsset Find(ProjectDocument doc, Guid id) =>
        doc.Scripts.FirstOrDefault(script => script.Id == id) ?? throw new InvalidDataException("脚本不存在。");

    private static void Validate(ScriptAsset asset)
    {
        if (asset is null || asset.Id == Guid.Empty || asset.Kind is not ("Code" or "Draw" or "Shader") ||
            string.IsNullOrWhiteSpace(asset.Label) || asset.Source is null || asset.Ports is null ||
            asset.Ports.Any(port => port is null))
        {
            throw new InvalidDataException("脚本资产标识、名称、类型、源码或端口无效。");
        }
    }
}
