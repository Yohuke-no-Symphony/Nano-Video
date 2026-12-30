using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

internal static class VersionDrawNodes
{
    // Walk upstream only from active effect outputs. Start at connected output ports in nested nodes so unconnected experiments add no dependencies.
    internal static IEnumerable<VisualNode> Reachable(GraphAsset[] graphs, TimelineSequence[] sequences, bool includeCode)
    {
        var definitions = graphs.ToDictionary(g => g.Id);
        var visited = new HashSet<(Guid Graph, Guid Node)>();
        var roots = new Stack<(GraphAsset Graph, Guid Output)>();
        foreach (var id in sequences.SelectMany(ProjectReferences.Effects).Where(e => e.Enabled && e.UsesGraph)
            .Select(e => e.GraphId).Distinct())
        {
            if (definitions.TryGetValue(id, out var graph))
            {
                // The timeline consumes only visual outputs. Preserve legacy Output nodes and GraphOutput nodes without port metadata.
                foreach (var output in graph.Graph.Nodes.Where(n => n.Kind == "Output" ||
                             n.Kind == "GraphOutput" && n.Ports is [] or [{ Type: "Layer" }]))
                {
                    roots.Push((graph, output.Id));
                }
            }
        }
        while (roots.TryPop(out var request))
        {
            var (graph, output) = request;
            var nodes = graph.Graph.Nodes.ToDictionary(n => n.Id);
            var inputs = graph.Graph.Connections.ToLookup(edge => edge.To);
            var writers = graph.Graph.Nodes.Where(n => n.Kind == "SetVariable")
                .ToLookup(n => n.Settings.GetValueOrDefault("Name")?.Trim());
            var pending = new Stack<Guid>();
            pending.Push(output);
            while (pending.TryPop(out var id))
            {
                if (!visited.Add((graph.Id, id)) || !nodes.TryGetValue(id, out var node))
                {
                    continue;
                }
                if (node.Kind == "Draw" || node.Kind == "Code" && (includeCode || node.Ports.Any(p => p.IsOutput && p.Type == "Layer")))
                {
                    yield return node;
                }
                if (node.Kind == "GetVariable" && writers[node.Settings.GetValueOrDefault("Name")?.Trim()].FirstOrDefault() is { } writer)
                {
                    pending.Push(writer.Id);
                }
                if (node.BlackboardInputId is { } source)
                {
                    pending.Push(source);
                }
                foreach (var edge in inputs[id])
                {
                    if (nodes.GetValueOrDefault(edge.From) is { Kind: "Subgraph", GraphId: { } child } &&
                        definitions.TryGetValue(child, out var nested) && Guid.TryParse(edge.Output.Split('.')[0], out var port))
                    {
                        roots.Push((nested, port));
                    }
                    pending.Push(edge.From);
                }
            }
        }
    }
}
