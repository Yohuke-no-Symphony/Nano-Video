using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Scenes;

internal static class NoteGroupSources
{
    internal static ProjectAsset[] Resolve(ProjectDocument document, GraphAsset owner, VisualNode group,
        EffectInstance? effect, GraphAsset root, Guid[] instancePath)
    {
        var graph = owner;
        var path = new Stack<(GraphAsset Graph, Guid Instance)>();
        if (instancePath.Length > 0)
        {
            graph = root;
            foreach (var id in instancePath)
            {
                var reference = graph.Graph.Nodes.FirstOrDefault(n => n.Id == id);
                if (document.Graphs.FirstOrDefault(g => g.Id == reference?.GraphId) is not { } child)
                {
                    return [];
                }
                path.Push((graph, id));
                graph = child;
            }
        }

        var node = group;
        var input = "notes";
        var seen = new HashSet<(Guid Graph, Guid Node, string Port)>();
        while (seen.Add((graph.Id, node.Id, input)))
        {
            var edge = graph.Graph.Connections.FirstOrDefault(c => c.To == node.Id && c.Input == input);
            var producer = graph.Graph.Nodes.FirstOrDefault(n => n.Id == edge?.From);
            if (producer?.BlackboardInputId is { } declaration)
            {
                producer = graph.Graph.Nodes.FirstOrDefault(n => n.Id == declaration);
            }

            if (producer is null)
            {
                return [];
            }
            if (producer.Kind == "GraphInput" && path.TryPop(out var parent))
            {
                graph = parent.Graph;
                node = graph.Graph.Nodes.Single(n => n.Id == parent.Instance);
                input = producer.Id.ToString("N");
                continue;
            }
            if (producer.Kind == "Subgraph" &&
                document.Graphs.FirstOrDefault(g => g.Id == producer.GraphId) is { } child &&
                Guid.TryParse(edge?.Output, out var output) &&
                child.Graph.Nodes.FirstOrDefault(n => n.Id == output && n.Kind == "GraphOutput") is { } target)
            {
                path.Push((graph, producer.Id));
                graph = child;
                node = target;
                input = "value";
                continue;
            }
            if (producer.Kind == "NoteGroups")
            {
                node = producer;
                input = "notes";
                continue;
            }
            if (producer.Kind is not ("Midi" or "GraphInput"))
            {
                return [];
            }
            if (effect is not null)
            {
                var ids = path.Reverse().Select(item => item.Instance).Append(producer.Id);
                var scoped = producer with { Id = ids.Aggregate(GraphReferences.InstanceId) };
                return SourceResolver.Assets(document, effect, scoped);
            }

            // Multiple timeline instances can use the default scheme. Offer all explicitly bound sources for selection.
            var candidates = SourceResolver.Assets(document, null, producer).AsEnumerable();
            if (path.Count == 0)
            {
                candidates = candidates.Concat(ProjectReferences.Sequences(document).SelectMany(sequence =>
                    ProjectReferences.Effects(sequence).Where(item => item.GraphId == graph.Id)
                        .SelectMany(item => SourceResolver.Assets(document with { Sequence = sequence }, item, producer))));
            }
            return candidates.DistinctBy(asset => asset.Id).ToArray();
        }
        return [];
    }
}
