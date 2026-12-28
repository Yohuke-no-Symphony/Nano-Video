using NanoVideo.Core.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Graph;

public static class GraphCompiler
{
    public static IReadOnlyList<string> Validate(NodeGraph graph, bool requireOutput = false)
    {
        return Inspect(graph, requireOutput).Errors;
    }

    public static VisualNode[] Order(NodeGraph graph, bool requireOutput = false) => Order(graph, requireOutput, null);

    internal static VisualNode[] Order(NodeGraph graph, bool requireOutput, IReadOnlySet<Guid>? active)
    {
        var result = Inspect(graph, requireOutput, active);
        if (result.Errors.Count != 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, result.Errors));
        }

        return result.OrderedNodes;
    }

    public static GraphInspection Inspect(NodeGraph graph, bool requireOutput = false) => Inspect(graph, requireOutput, null);

    // 展开子图前只检查显式连线。变量的活动范围由展开后真正参与求值的节点决定。
    internal static IReadOnlyList<string> ValidateStructure(NodeGraph graph) => Inspect(graph, false, new HashSet<Guid>()).Errors;

    private static GraphInspection Inspect(NodeGraph graph, bool requireOutput, IReadOnlySet<Guid>? active)
    {
        Dictionary<Guid, VisualNode> nodes = [];
        Dictionary<(Guid Node, string Port, bool Output), NodePort> ports = [];
        Dictionary<(Guid Node, string Port), Connection> incoming = [];
        HashSet<Guid> invalidNodes = [];
        HashSet<Connection> invalidConnections = [];
        List<string> errors = [];

        foreach (var node in graph.Nodes)
        {
            if (node.Id == Guid.Empty || !nodes.TryAdd(node.Id, node))
            {
                errors.Add(LanguageCatalog.Format("GraphInvalidNodeId", NodeLabels.Title(node)));
                invalidNodes.Add(node.Id);
                continue;
            }

            foreach (var port in NodeInputs.Endpoints(node))
            {
                if (string.IsNullOrWhiteSpace(port.Id) || !ports.TryAdd((node.Id, port.Id, port.IsOutput), port))
                {
                    errors.Add(LanguageCatalog.Format("GraphInvalidPortId",
                        NodeLabels.Title(node), NodeLabels.Port(node, port)));
                    invalidNodes.Add(node.Id);
                }
            }
        }

        foreach (var reader in nodes.Values.Where(node => node.Kind == "BlackboardRead"))
        {
            if (reader.BlackboardInputId is not { } id || !nodes.TryGetValue(id, out var input) ||
                !GraphBlackboard.IsSource(input))
            {
                errors.Add(LanguageCatalog.Format("GraphBlackboardMissingInput", reader.Label));
                invalidNodes.Add(reader.Id);
            }
            else if (reader.Ports is not [{ Id: "value", IsOutput: true } port] || port.Type != input.Ports[0].Type)
            {
                errors.Add(LanguageCatalog.Get("GraphInvalidInterface"));
                invalidNodes.Add(reader.Id);
            }
        }

        var outputs = graph.Nodes.Where(node => node.Kind == "Output").ToArray();
        if (outputs.Length > 1 || requireOutput && outputs.Length == 0)
        {
            invalidNodes.UnionWith(outputs.Select(node => node.Id));
            errors.Add(LanguageCatalog.Get("GraphOutputCount"));
        }

        foreach (var edge in graph.Connections)
        {
            if (!nodes.TryGetValue(edge.From, out var from) || !nodes.TryGetValue(edge.To, out var to))
            {
                errors.Add(LanguageCatalog.Format("GraphMissingConnectionNode", edge.Output, edge.Input));
                invalidConnections.Add(edge);
                continue;
            }

            if (!ports.TryGetValue((edge.From, edge.Output, true), out var output) ||
                !ports.TryGetValue((edge.To, edge.Input, false), out var input))
            {
                errors.Add(LanguageCatalog.Format("GraphInvalidConnectionPort",
                    NodeLabels.Title(from), edge.Output, NodeLabels.Title(to), edge.Input));
                invalidConnections.Add(edge);
                continue;
            }

            if (output.Type != input.Type)
            {
                errors.Add(LanguageCatalog.Format("GraphConnectionTypeMismatch",
                    NodeLabels.Title(from), NodeLabels.Port(from, output), output.Type,
                    NodeLabels.Title(to), NodeLabels.Port(to, input), input.Type));
                invalidConnections.Add(edge);
            }

            if (!incoming.TryAdd((edge.To, edge.Input), edge))
            {
                errors.Add(LanguageCatalog.Format("GraphMultipleInputConnections",
                    NodeLabels.Title(to), NodeLabels.Port(to, input)));
                invalidConnections.Add(incoming[(edge.To, edge.Input)]);
                invalidConnections.Add(edge);
            }
        }

        HashSet<(Guid Node, string Port, bool Output)> blocked = [];
        foreach (var node in nodes.Values)
        {
            foreach (var vector in NodeInputs.Vectors(node))
            {
                var whole = incoming.GetValueOrDefault((node.Id, vector.Id));
                foreach (var component in NodeInputs.Components(node, vector))
                {
                    if (whole is not null)
                    {
                        blocked.Add((node.Id, component.Id, false));
                    }
                    if (!incoming.TryGetValue((node.Id, component.Id), out var axis))
                    {
                        continue;
                    }
                    blocked.Add((node.Id, vector.Id, false));
                    if (whole is not null)
                    {
                        invalidConnections.Add(whole);
                        invalidConnections.Add(axis);
                        errors.Add(LanguageCatalog.Format("GraphMultipleInputConnections",
                            NodeLabels.Title(node), NodeLabels.Port(node, vector)));
                    }
                }
            }
        }

        // 编辑时报告全图的命名问题。执行时只解析目标依赖的变量，仍检查所有实体连线。
        foreach (var duplicate in nodes.Values.Where(n => n.Kind == "SetVariable").GroupBy(NodeInputs.Name)
            .Where(group => group.Count() > 1 && (active is null || group.Any(n => active.Contains(n.Id)))))
        {
            invalidNodes.UnionWith(duplicate.Select(node => node.Id));
            errors.Add(LanguageCatalog.Format("GraphVariableMultipleWriters", NodeLabels.Variable(duplicate.First())));
        }
        var bindings = Bindings(nodes.Values).Where(edge => active is null || active.Contains(edge.To)).ToArray();
        foreach (var binding in bindings)
        {
            var writer = nodes[binding.From];
            var reader = nodes[binding.To];
            var write = ports.GetValueOrDefault((writer.Id, "value", true));
            var read = ports.GetValueOrDefault((reader.Id, "value", true));
            if (write is null || read is null || write.Type != read.Type || write.Type is not ("Number" or "Vector2") ||
                ports.GetValueOrDefault((writer.Id, "value", false))?.Type != write.Type)
            {
                invalidNodes.Add(writer.Id);
                invalidNodes.Add(reader.Id);
                errors.Add(LanguageCatalog.Format("GraphConnectionTypeMismatch",
                    NodeLabels.Title(writer), NodeLabels.Variable(writer), write?.Type ?? "",
                    NodeLabels.Title(reader), NodeLabels.Variable(reader), read?.Type ?? ""));
            }
        }
        var unbound = nodes.Values.Where(node => node.Kind == "GetVariable" && (active is null || active.Contains(node.Id)))
            .ExceptBy(bindings.Select(edge => edge.To), node => node.Id);
        foreach (var node in unbound)
        {
            invalidNodes.Add(node.Id);
            errors.Add(LanguageCatalog.Format("GraphVariableMissingWriter", NodeLabels.Variable(node)));
        }
        var dependencies = graph.Connections.Concat(bindings).Where(edge => !invalidConnections.Contains(edge)).ToArray();
        var ordered = Sort(nodes, dependencies, invalidConnections, errors);
        foreach (var edge in invalidConnections)
        {
            invalidNodes.Add(edge.From);
            invalidNodes.Add(edge.To);
        }
        invalidConnections.ExceptWith(bindings);
        return new(errors, invalidNodes, invalidConnections, errors.Count == 0 ? ordered : [])
        {
            BlockedInputs = blocked,
            Ports = ports,
            Dependencies = dependencies
        };
    }

    // 按名读取仍然是数据依赖，需要与可见连线一起参与拓扑排序和环检测。
    internal static Connection[] Bindings(IEnumerable<VisualNode> nodes)
    {
        var writers = nodes.Where(node => node.Kind == "SetVariable").ToLookup(NodeInputs.Name);
        return nodes.Where(node => node.Kind == "GetVariable")
            .SelectMany(node => writers[NodeInputs.Name(node)].Take(1)
                .Select(writer => new Connection(writer.Id, "value", node.Id, "value"))).ToArray();
    }

    private static VisualNode[] Sort(Dictionary<Guid, VisualNode> nodes, Connection[] connections,
        HashSet<Connection> invalid, List<string> errors)
    {
        // 显式栈记录当前依赖路径，避免把依赖环下游的合法连接一起标红。
        var inputs = connections.ToLookup(edge => edge.To);
        var dependencies = nodes.Keys.ToDictionary(id => id, id => inputs[id].ToArray());
        List<VisualNode> order = [];
        HashSet<Guid> complete = [];
        Dictionary<Guid, int> visiting = [];
        List<(Guid Id, int Next)> path = [];
        foreach (var id in nodes.Keys)
        {
            if (complete.Contains(id))
            {
                continue;
            }

            path.Add((id, 0));
            visiting.Add(id, 0);
            while (path.Count > 0)
            {
                var (current, next) = path[^1];
                if (next == dependencies[current].Length)
                {
                    path.RemoveAt(path.Count - 1);
                    visiting.Remove(current);
                    complete.Add(current);
                    order.Add(nodes[current]);
                    continue;
                }

                var edge = dependencies[current][next];
                path[^1] = (current, next + 1);
                if (visiting.TryGetValue(edge.From, out var start))
                {
                    errors.Add(LanguageCatalog.Format("GraphCircularDependency",
                        NodeLabels.Title(nodes[edge.From]), NodeLabels.Title(nodes[current])));
                    for (var i = start; i < path.Count; i++)
                    {
                        invalid.Add(dependencies[path[i].Id][path[i].Next - 1]);
                    }
                }
                else if (!complete.Contains(edge.From))
                {
                    visiting.Add(edge.From, path.Count);
                    path.Add((edge.From, 0));
                }
            }
        }
        return order.ToArray();
    }
}
