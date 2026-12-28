using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

public static class SubgraphExtraction
{
    public static (GraphAsset Asset, NodeGraph Parent, VisualNode Instance) Extract(
        NodeGraph graph, IReadOnlySet<Guid> selection, string name)
    {
        var members = graph.Nodes.Where(node => selection.Contains(node.Id)).ToList();
        if (members.Count == 0 || members.Any(node => node.Kind is "GraphInput" or "GraphOutput" or "Output"))
        {
            throw new InvalidDataException(LanguageCatalog.Get("GraphExtractionSelection"));
        }
        foreach (var group in graph.Nodes.Where(node => NodeInputs.HasName(node.Kind))
            .GroupBy(node => (Variable: node.Kind is "SetVariable" or "GetVariable", Name: NodeInputs.Name(node))))
        {
            if (group.Any(node => selection.Contains(node.Id)) && group.Any(node => !selection.Contains(node.Id)))
            {
                throw new InvalidDataException(LanguageCatalog.Format("GraphExtractionGroup", NodeLabels.Variable(group.First())));
            }
        }
        var left = members.Min(node => node.X);
        var top = members.Min(node => node.Y);
        var right = members.Max(node => node.X);
        var inputs = 0;
        var outputs = 0;
        var instanceId = Guid.NewGuid();
        Dictionary<(Guid From, string Output), VisualNode> published = [];
        List<Connection> inner = [];
        List<Connection> outer = [];
        foreach (var edge in graph.Connections)
        {
            var fromInside = selection.Contains(edge.From);
            var toInside = selection.Contains(edge.To);
            if (fromInside == toInside)
            {
                (fromInside ? inner : outer).Add(edge);
                continue;
            }

            if (!published.TryGetValue((edge.From, edge.Output), out var terminal))
            {
                var source = graph.Nodes.FirstOrDefault(node => node.Id == edge.From);
                var port = source?.Ports.FirstOrDefault(port => port.Id == edge.Output && port.IsOutput)
                    ?? throw new InvalidDataException(LanguageCatalog.Get("GraphExtractionBoundary"));
                var label = $"{NodeLabels.Title(source!)} · {NodeLabels.Port(source!, port)}";
                terminal = Subgraphs.Port(toInside, label, port.Type,
                    toInside ? left - 260 : right + 260, top + 120 * (toInside ? inputs++ : outputs++));
                members.Add(terminal);
                published.Add((edge.From, edge.Output), terminal);
                if (toInside)
                {
                    outer.Add(edge with { To = instanceId, Input = terminal.Id.ToString("N") });
                }
                else
                {
                    inner.Add(edge with { To = terminal.Id, Input = "value" });
                }
            }
            if (toInside)
            {
                inner.Add(edge with { From = terminal.Id, Output = "value" });
            }
            else
            {
                outer.Add(edge with { From = instanceId, Output = terminal.Id.ToString("N") });
            }
        }
        GraphAsset asset = new(Guid.NewGuid(), name, new(members.ToArray(), inner.ToArray()));
        var instance = Subgraphs.Instance(asset, left, top) with { Id = instanceId };
        NodeGraph parent = new([.. graph.Nodes.Where(node => !selection.Contains(node.Id)), instance], outer.ToArray());
        if (GraphCompiler.ValidateStructure(parent).FirstOrDefault() is { } error)
        {
            throw new InvalidDataException(LanguageCatalog.Format("GraphExtractionFailed", error));
        }
        return (asset, parent, instance);
    }
}
