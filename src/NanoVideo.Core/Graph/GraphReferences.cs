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
                if (active.Contains(id))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("SubgraphCircularReference",
                        string.Join(" → ", path.Append(child.Name))));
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
}
