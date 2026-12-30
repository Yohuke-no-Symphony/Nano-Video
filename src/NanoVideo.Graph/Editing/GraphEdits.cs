using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

public static class GraphEdits
{
    public static ProjectDocument Replace(ProjectDocument document, Guid graphId, NodeGraph graph)
    {
        var original = document.Graphs.SingleOrDefault(item => item.Id == graphId)
            ?? throw new InvalidDataException(LanguageCatalog.Get("GraphOpenEditable"));
        if (original.Graph == graph)
        {
            return document;
        }
        GraphInputReferences.CheckRemoved(document, graphId, graph);
        var updated = original with { Graph = GraphBlackboard.Refresh(graph) };
        var graphs = document.Graphs.Select(item => item.Id == graphId ? updated : item).ToArray();
        if (!Subgraphs.Ports(original).SequenceEqual(Subgraphs.Ports(updated)))
        {
            // Map ports by declaration ID so renaming or reordering leaves instance settings and wires intact.
            graphs = graphs.Select(item => item with { Graph = Subgraphs.Refresh(item.Graph, graphs) }).ToArray();
        }
        return document with { Graphs = graphs };
    }

    public static NodeGraph Connect(NodeGraph graph, Connection wire, Connection? expected)
    {
        if (graph.Connections.Contains(wire))
        {
            return graph;
        }
        var existing = graph.Connections.SingleOrDefault(edge => edge.To == wire.To && edge.Input == wire.Input);
        if (existing != expected || !GraphCompiler.Inspect(graph).ConnectionTargets((wire.From, wire.Output, true))
                .Contains((wire.To, wire.Input, false)))
        {
            throw new InvalidDataException(LanguageCatalog.Get("GraphInvalidInterface"));
        }
        return graph with { Connections = [.. graph.Connections.Where(edge => edge != existing), wire] };
    }

    public static NodeGraph Disconnect(NodeGraph graph, Connection wire)
    {
        if (!graph.Connections.Contains(wire))
        {
            throw new InvalidDataException(LanguageCatalog.Get("GraphInvalidInterface"));
        }
        return graph with { Connections = graph.Connections.Where(edge => edge != wire).ToArray() };
    }

    public static NodeGraph Remove(NodeGraph graph, IReadOnlySet<Guid> ids)
    {
        foreach (var input in GraphBlackboard.Inputs(graph).Where(node => ids.Contains(node.Id)))
        {
            graph = GraphBlackboard.Remove(graph, input.Id);
        }
        return new(graph.Nodes.Where(node => !ids.Contains(node.Id)).ToArray(),
            graph.Connections.Where(edge => !ids.Contains(edge.From) && !ids.Contains(edge.To)).ToArray());
    }
}
