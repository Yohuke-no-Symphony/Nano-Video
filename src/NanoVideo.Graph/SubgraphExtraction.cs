using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

public static class SubgraphExtraction
{
    public static (GraphAsset Asset, NodeGraph Parent, VisualNode Instance) Extract(
        NodeGraph graph, IReadOnlySet<Guid> selection, string name, GraphKind mode = GraphKind.Generator)
    {
        var members = graph.Nodes.Where(node => selection.Contains(node.Id)).ToList();
        var kind = mode switch
        {
            GraphKind.Subgraph => GraphKind.Generator,
            GraphKind.ShaderSubgraph => GraphKind.Shader,
            _ => mode
        };
        if (members.Count == 0 || members.Any(node => !GraphModes.CanExtract(mode, node.Kind)))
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

        // Implicit read dependencies also cross selection boundaries. Reads and direct wires from the same declaration share one subgraph input.
        var byId = graph.Nodes.ToDictionary(node => node.Id);
        Dictionary<Guid, Guid> inputsById = [];
        for (var i = 0; i < members.Count; i++)
        {
            var reader = members[i];
            if (reader.Kind != "BlackboardRead")
            {
                continue;
            }
            if (reader.BlackboardInputId is not { } id || !byId.TryGetValue(id, out var input) ||
                !GraphBlackboard.IsSource(input))
            {
                throw new InvalidDataException(LanguageCatalog.Format("GraphBlackboardMissingInput", reader.Label));
            }
            if (!inputsById.ContainsKey(id))
            {
                var terminal = new VisualNode(Guid.NewGuid(), "GraphInput", input.Label, left - 260, top + 120 * inputs++)
                {
                    Ports = [.. input.Ports]
                };
                members.Add(terminal);
                published.Add((id, "value"), terminal);
                inputsById.Add(id, terminal.Id);
                outer.Add(new(id, "value", instanceId, terminal.Id.ToString("N")));
            }
            members[i] = reader.RemapBlackboardInput(inputsById);
        }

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
                var source = byId.GetValueOrDefault(edge.From);
                var port = (source is null ? null : NodeInputs.Endpoints(source).FirstOrDefault(p => p.Id == edge.Output && p.IsOutput))
                    ?? throw new InvalidDataException(LanguageCatalog.Get("GraphExtractionBoundary"));
                var label = $"{NodeLabels.Title(source!)} · {NodeLabels.Port(source!, port)}";
                var x = toInside ? left - 260 : right + 260;
                var y = top + 120 * (toInside ? inputs++ : outputs++);
                terminal = GraphModes.IsShader(kind)
                    ? ShaderGraphs.Port(toInside, label, port.Type, x, y)
                    : Subgraphs.Port(toInside, label, port.Type, x, y);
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
        if (outputs == 0)
        {
            // If the selection has no downstream connections, expose terminal node results and keep internal calculations private.
            foreach (var member in members.Where(node => node.Kind != "GraphInput" &&
                         !graph.Connections.Any(edge => edge.From == node.Id)).ToArray())
            {
                foreach (var output in member.Ports.Where(port => port.IsOutput &&
                             GraphModes.OutputTypes(kind).Contains(port.Type)))
                {
                    var label = $"{NodeLabels.Title(member)} · {NodeLabels.Port(member, output)}";
                    var terminal = GraphModes.Output(label, output.Type, right + 260, top + 120 * outputs++);
                    members.Add(terminal);
                    inner.Add(new(member.Id, output.Id, terminal.Id, "value"));
                }
            }
            if (outputs == 0)
            {
                throw new InvalidDataException(LanguageCatalog.Format("GraphSubgraphNeedsOutput", name));
            }
        }
        GraphAsset asset = new(Guid.NewGuid(), name, new(members.ToArray(), inner.ToArray())) { Kind = kind };
        var instance = Subgraphs.Instance(asset, left, top) with { Id = instanceId };
        NodeGraph parent = new([.. graph.Nodes.Where(node => !selection.Contains(node.Id)), instance], outer.ToArray());
        if (GraphCompiler.ValidateStructure(parent).FirstOrDefault() is { } error)
        {
            throw new InvalidDataException(LanguageCatalog.Format("GraphExtractionFailed", error));
        }
        return (asset, parent, instance);
    }
}
