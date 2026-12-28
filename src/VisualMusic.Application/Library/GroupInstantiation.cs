using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Library;

internal sealed class GroupInstantiation
{
    private readonly Dictionary<Guid, Guid> graphIds = [];
    private readonly Dictionary<Guid, Dictionary<Guid, Guid>> nodeIds = [];
    private readonly Dictionary<Guid, Guid> scriptIds = [];
    private readonly Dictionary<Guid, Guid> assetIds;
    private readonly ProjectDocument package;

    public GroupInstantiation(ProjectDocument package, Dictionary<Guid, Guid> assets)
    {
        this.package = package;
        assetIds = assets;
        nodeIds[Guid.Empty] = (package.Graph?.Nodes ?? []).ToDictionary(node => node.Id, _ => Guid.NewGuid());
        foreach (var asset in package.Graphs)
        {
            graphIds.Add(asset.Id, Guid.NewGuid());
            nodeIds.Add(asset.Id, asset.Graph.Nodes.ToDictionary(node => node.Id, _ => Guid.NewGuid()));
        }
    }

    public ProjectDocument Insert(ProjectDocument target, string? directory, double? x, double? y)
    {
        var graph = target.Graph!;
        var source = package.Graph!;
        var dx = (x ?? graph.Nodes.Select(node => node.X).DefaultIfEmpty(-195).Max() + 225) - source.Nodes.Min(node => node.X);
        var dy = (y ?? graph.Nodes.Select(node => node.Y).DefaultIfEmpty(40).Min()) - source.Nodes.Min(node => node.Y);
        var result = Instantiate(target, directory, dx, dy);
        var added = result.Graph!;
        return result with
        {
            Graph = new([.. graph.Nodes, .. added.Nodes], [.. graph.Connections, .. added.Connections])
        };
    }

    internal ProjectDocument Instantiate(ProjectDocument target, string? directory, double dx = 0, double dy = 0)
    {
        var scripts = new List<ScriptAsset>();
        var copied = new Dictionary<Guid, Guid>();
        foreach (var script in package.Scripts)
        {
            // 自定义 C# 类保留原命名空间。相同源码复用已有文件，不重复声明同一个类。
            if (script.Kind != "Shader" && ScriptAsset.IsFullSource(script.Source) && !ScriptClassSource.IsGenerated(script.Source))
            {
                var same = target.Scripts.FirstOrDefault(s => !s.Missing && s.Kind == script.Kind && s.Source == script.Source);
                if (same is not null)
                {
                    scriptIds.Add(script.Id, same.Id);
                    continue;
                }
                if (script.TypeName is { Length: > 0 } type && target.Scripts.Any(s => s.TypeName == type))
                {
                    throw new InvalidDataException($"工程内已有不同版本的类「{type}」，请先消除名称冲突。");
                }
            }
            var id = Guid.NewGuid();
            scriptIds.Add(script.Id, id);
            copied.Add(script.Id, id);
            scripts.Add(script with { Id = id, Path = null, SourceHash = null, Ports = [.. script.Ports] });
        }

        var definitions = CopyDefinitions(target, directory);
        var combined = target with
        {
            Scripts = [.. target.Scripts, .. scripts],
            Graphs = [.. target.Graphs, .. definitions],
            Graph = package.Graph is { } graph ? Clone(graph, Guid.Empty, dx, dy) : target.Graph
        };
        return GroupFolders.Merge(combined, package, copied, assetIds);
    }

    internal Track[] CopyVisualTracks()
    {
        string Port(Guid graph, string key) => nodeIds.TryGetValue(graph, out var nodes) &&
            Guid.TryParseExact(key, "N", out var id) && nodes.TryGetValue(id, out var mapped)
                ? mapped.ToString("N") : key;
        return SequenceCopy.Duplicate(package.Sequence, assetIds, graphIds, Port).Tracks;
    }

    private GraphAsset[] CopyDefinitions(ProjectDocument target, string? directory)
    {
        var names = target.Graphs.Select(item => item.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var paths = target.Graphs.Select(item => item.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<GraphAsset> copies = [];
        foreach (var graph in package.Graphs)
        {
            var category = AssetFolders.GraphDirectory(graph.Kind);
            var folder = Path.GetDirectoryName(graph.Path)?.Replace('\\', '/');
            var name = graph.Name;
            string path;
            for (var index = 2; ; index++)
            {
                path = TimelineFiles.RelativeName(string.IsNullOrEmpty(folder) ? "Assets/" + category : folder, name, ".vmgraph");
                if (!names.Contains(name) && !paths.Contains(path) &&
                    (directory is null || !File.Exists(TimelineFiles.Resolve(directory, path, category, ".vmgraph"))))
                {
                    break;
                }
                name = $"{graph.Name} {index}";
            }
            names.Add(name);
            paths.Add(path);
            copies.Add(graph with
            {
                Id = graphIds[graph.Id], Name = name, Graph = Clone(graph.Graph, graph.Id, 0, 0), Path = path
            });
        }
        return copies.ToArray();
    }

    private NodeGraph Clone(NodeGraph source, Guid owner, double dx, double dy)
    {
        var ids = nodeIds[owner];
        var byId = source.Nodes.ToDictionary(node => node.Id);
        var groups = source.Nodes.Where(node => node.GroupId.HasValue).Select(node => node.GroupId!.Value)
            .Distinct().ToDictionary(id => id, _ => Guid.NewGuid());

        // 公开端口由目标图里的接口节点标识派生。父图连线和实例覆盖值也必须跟随接口一起重映射。
        string Port(VisualNode node, string key) => node.GraphId is { } child && Guid.TryParseExact(key, "N", out var id)
            && nodeIds[child].TryGetValue(id, out var mapped) ? mapped.ToString("N") : key;

        var nodes = source.Nodes.Select(node => node with
        {
            Id = ids[node.Id], X = node.X + dx, Y = node.Y + dy,
            GroupId = node.GroupId is { } group ? groups[group] : null,
            GraphId = node.GraphId is { } child ? graphIds[child] : null,
            AssetId = node.AssetId is { } asset ? assetIds[asset] : null,
            ScriptId = node.ScriptId is { } script ? scriptIds[script] : null,
            Settings = node.Settings.ToDictionary(pair => Port(node, pair.Key), pair => pair.Value),
            Ports = node.Ports.Select(port => port with { Id = Port(node, port.Id) }).ToArray()
        }).ToArray();
        var edges = source.Connections.Select(edge => new Connection(
            ids[edge.From], Port(byId[edge.From], edge.Output), ids[edge.To], Port(byId[edge.To], edge.Input))).ToArray();
        return new(nodes, edges);
    }
}
