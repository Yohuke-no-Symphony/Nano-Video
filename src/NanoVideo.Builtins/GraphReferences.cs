using System.Security.Cryptography;
using NanoVideo.Localization;

namespace NanoVideo.Core.Graph;

public static class GraphReferences
{
    public static GraphAsset[] Resolve(NodeGraph graph, IReadOnlyList<GraphAsset> definitions, GraphAsset? owner = null)
    {
        Dictionary<Guid, GraphAsset> index = [];
        foreach (var asset in definitions)
        {
            if (asset.Id == Guid.Empty || !index.TryAdd(asset.Id, asset))
            {
                throw new InvalidDataException(LanguageCatalog.Format("SubgraphInvalidId", asset.Name));
            }
        }
        HashSet<Guid> complete = [];
        HashSet<Guid> active = [];
        List<string> path = [];
        Stack<(NodeGraph Graph, GraphAsset? Owner, int Next)> work = [];
        work.Push((graph, owner, 0));
        while (work.TryPop(out var entry))
        {
            if (entry.Next == 0 && entry.Owner is { } parent)
            {
                path.Add(parent.Name);
                active.Add(parent.Id);
            }
            var i = entry.Next;
            for (; i < entry.Graph.Nodes.Length; i++)
            {
                var node = entry.Graph.Nodes[i];
                if (node.Kind != "Subgraph")
                {
                    continue;
                }
                if (node.GraphId is not { } id || !index.TryGetValue(id, out var child))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("SubgraphReferenceMissing",
                        string.Join(" → ", path.Append(node.Label))));
                }
                if (entry.Owner is { } ownerGraph &&
                    (ownerGraph.Kind is GraphKind.Shader or GraphKind.ShaderSubgraph) !=
                    (child.Kind is GraphKind.Shader or GraphKind.ShaderSubgraph))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("GraphNodeNotSupported",
                        string.Join(" → ", path.Append(child.Name))));
                }
                if (active.Contains(id))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("SubgraphCircularReference",
                        string.Join(" → ", path.Append(child.Name)))) { Data = { ["Cycle"] = true } };
                }
                if (!complete.Contains(id))
                {
                    work.Push((entry.Graph, entry.Owner, i + 1));
                    work.Push((child.Graph, child, 0));
                    break;
                }
            }
            if (i == entry.Graph.Nodes.Length && entry.Owner is { } finished)
            {
                complete.Add(finished.Id);
                active.Remove(finished.Id);
                path.RemoveAt(path.Count - 1);
            }
        }
        return definitions.Where(asset => complete.Contains(asset.Id)).ToArray();
    }

    // Use the same node IDs as subgraph expansion so instances sharing a definition can override values independently.
    public static IEnumerable<(GraphAsset Owner, VisualNode Node, Guid[] Path, Guid Id)> NoteGroups(
        GraphAsset root, IReadOnlyList<GraphAsset> definitions)
    {
        var pending = new Queue<(GraphAsset Graph, Guid[] Path, Guid? Parent)>();
        pending.Enqueue((root, [], null));
        while (pending.TryDequeue(out var entry))
        {
            foreach (var node in entry.Graph.Graph.Nodes)
            {
                if (node.Kind == "NoteGroups")
                {
                    var id = entry.Parent is { } owner ? InstanceId(owner, node.Id) : node.Id;
                    yield return (entry.Graph, node, entry.Path, id);
                }
                if (node.Kind == "Subgraph" && !entry.Path.Contains(node.Id) &&
                    definitions.FirstOrDefault(g => g.Id == node.GraphId) is { } child)
                {
                    var id = entry.Parent is { } parent ? InstanceId(parent, node.Id) : node.Id;
                    pending.Enqueue((child, [.. entry.Path, node.Id], id));
                }
            }
        }
    }

    public static Guid InstanceId(Guid owner, Guid node)
    {
        Span<byte> bytes = stackalloc byte[32];
        owner.TryWriteBytes(bytes);
        node.TryWriteBytes(bytes[16..]);
        return new Guid(SHA256.HashData(bytes).AsSpan(0, 16));
    }
}
