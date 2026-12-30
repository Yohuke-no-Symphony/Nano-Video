using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using Socket = (System.Guid Node, string Port, bool Output);

namespace NanoVideo.Graph;

internal sealed class SubgraphExpansion(IReadOnlyList<GraphAsset> definitions, bool shader = false)
{
    private readonly Dictionary<Socket, Socket> links = [];
    private readonly Dictionary<Socket, (string Instance, string Input)> requiredInputs = [];
    private readonly List<VisualNode> nodes = [];
    private readonly Queue<(NodeGraph Graph, VisualNode? Instance)> pending = [];

    public NodeGraph Expand(NodeGraph root)
    {
        pending.Enqueue((root, null));
        while (pending.TryDequeue(out var entry))
        {
            Add(Subgraphs.Refresh(entry.Graph, definitions), entry.Instance);
        }

        // Connect producers directly to consumers to preserve audio track identity, lazy branches and For scope.
        List<Connection> wires = [];
        foreach (var node in nodes)
        {
            foreach (var port in NodeInputs.Endpoints(node).Where(p => !p.IsOutput))
            {
                Socket socket = (node.Id, port.Id, false);
                while (links.TryGetValue(socket, out var source))
                {
                    socket = source;
                }
                // An unused pass-through port has no consumer and needs no asset.
                if (requiredInputs.TryGetValue(socket, out var missing))
                {
                    throw new InvalidDataException(LanguageCatalog.Format("GraphReferenceInputRequired", missing.Instance, missing.Input));
                }
                if (socket.Output)
                {
                    wires.Add(new(socket.Node, socket.Port, node.Id, port.Id));
                }
            }
        }
        return new(nodes.ToArray(), wires.ToArray());
    }

    private void Add(NodeGraph graph, VisualNode? instance)
    {
        if (GraphCompiler.ValidateStructure(graph).FirstOrDefault() is { } error)
        {
            throw new InvalidDataException(LanguageCatalog.Format("GraphStructureError",
                instance?.Label ?? LanguageCatalog.Get("GraphRootLabel"), error));
        }
        Guid Map(Guid node) => instance is null ? node : GraphReferences.InstanceId(instance.Id, node);
        foreach (var edge in graph.Connections)
        {
            links.Add((Map(edge.To), edge.Input, false), (Map(edge.From), edge.Output, true));
        }

        foreach (var original in graph.Nodes)
        {
            var node = original with { Id = Map(original.Id) };
            var port = original.Id.ToString("N");
            switch (node.Kind)
            {
                case "Subgraph":
                    var definition = definitions.First(d => d.Id == node.GraphId);
                    var body = shader ? ShaderGraphs.FunctionGraph(definition) : definition.Graph;
                    pending.Enqueue((body, node));
                    break;
                case "BlackboardRead":
                    // Reads and declarations share an output to preserve the sample source's identity. Nested instances use local declarations.
                    foreach (var endpoint in NodeInputs.Endpoints(node))
                    {
                        links.Add((node.Id, endpoint.Id, true), (Map(original.BlackboardInputId!.Value), endpoint.Id, true));
                    }
                    break;
                case "GraphInput" when shader && instance is null:
                    nodes.Add(node);
                    break;
                case "GraphInput" or "GraphOutput" when instance is null:
                    throw new InvalidDataException(LanguageCatalog.Get("GraphRootHasInterface"));
                case "Output" when instance is not null:
                    throw new InvalidDataException(LanguageCatalog.Format("GraphSubgraphNeedsOutput", instance.Label));
                case "GraphInput" or "GraphOutput" when node.Ports[0].Type == "Vector2":
                    AddVectorInterface(node, instance!, port);
                    break;
                case "GraphInput":
                    Socket external = (instance!.Id, port, false);
                    if (!links.ContainsKey(external) && node.AssetId.HasValue && !shader &&
                        node.Ports[0].Type is "Layer" or "Audio" or "Notes")
                    {
                        // Use the asset declared on the graph for unwired inputs. The instance path isolates it from parent bindings.
                        nodes.Add(node with { Kind = "EffectInput" });
                    }
                    else if (!links.ContainsKey(external) && !LogicGraphs.Types.Contains(node.Ports[0].Type))
                    {
                        requiredInputs.Add((node.Id, "value", true), (instance.Label, node.Label));
                    }
                    else if (node.Ports[0].Type == "Number" && !links.ContainsKey(external))
                    {
                        nodes.Add(Constant(node, NodeInputs.Text(instance, port)));
                    }
                    else if (node.Ports[0].Type is "Vector3" or "Vector4" && !links.ContainsKey(external))
                    {
                        var value = NodeInputs.Channels(instance, instance.Ports.Single(p => p.Id == port && !p.IsOutput));
                        var constant = shader ? ShaderGraphs.CreateNode("Shader" + node.Ports[0].Type, node.X, node.Y)
                            : NodeCatalog.Create(value.Count == 3 ? "CombineVector3" : "CombineColor", node.X, node.Y);
                        var axes = !shader && value.Count == 4 ? "rgba" : "xyzw";
                        for (var axis = 0; axis < value.Count; axis++)
                        {
                            constant.Settings[axes[axis].ToString()] =
                                value[axis].ToString("R", System.Globalization.CultureInfo.InvariantCulture);
                        }
                        nodes.Add(constant with { Id = node.Id, Label = node.Label });
                    }
                    else
                    {
                        links.Add((node.Id, "value", true), external);
                    }
                    break;
                case "GraphOutput":
                    if (!links.ContainsKey((node.Id, "value", false)) && node.Ports[0].Type == "Number")
                    {
                        nodes.Add(Constant(node, NodeInputs.Text(node, "value")));
                        links.Add((instance!.Id, port, true), (node.Id, "value", true));
                    }
                    else
                    {
                        links.Add((instance!.Id, port, true), (node.Id, "value", false));
                    }
                    break;
                default:
                    if (instance is not null && NodeInputs.HasName(node.Kind))
                    {
                        var settings = new Dictionary<string, string>(node.Settings)
                        {
                            ["Name"] = $"{instance.Id:N}/{NodeInputs.Name(node)}"
                        };
                        node = node with { Settings = settings };
                    }
                    nodes.Add(node);
                    break;
            }
        }
    }

    // Subgraph boundaries support one wired and one manual axis, or reading one component from an entire vector.
    private void AddVectorInterface(VisualNode node, VisualNode instance, string key)
    {
        var input = node.Kind == "GraphInput";
        var value = input ? NodeInputs.Vector(instance, key) : NodeInputs.Vector(node, "value");
        nodes.Add(node with
        {
            Kind = "VectorRelay",
            Settings = [],
            Ports =
            [
                new("value", node.Label, "Vector2", false) { VectorDefaultValue = value },
                new("value", node.Label, "Vector2", true)
            ]
        });

        void Route(string inner, string outer)
        {
            if (input)
            {
                links.Add((node.Id, inner, false), (instance.Id, outer, false));
            }
            else
            {
                links.Add((instance.Id, outer, true), (node.Id, inner, true));
            }
        }
        Route("value", key);
        var inner = VectorPorts.Components(node.Kind, "value");
        var outer = VectorPorts.Components(instance.Kind, key);
        Route(inner.X, outer.X);
        Route(inner.Y, outer.Y);
    }

    private static VisualNode Constant(VisualNode node, string value) => NodeCatalog.Create("Number", node.X, node.Y) with
    {
        Id = node.Id, Label = node.Label, Settings = new() { ["value"] = value }
    };
}
