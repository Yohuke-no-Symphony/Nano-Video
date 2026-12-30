using System.Globalization;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Automation;

internal sealed partial class McpEditBatch
{
    private readonly Dictionary<Guid, int> changedGraphs = [];

    private ProjectDocument EditGraph(ProjectDocument document, McpEditArguments input, string op, int operationIndex)
    {
        if (timelineId.HasValue)
        {
            throw Mixed();
        }
        if (op is "graph_add" or "graph_extract")
        {
            return AddGraph(document, input, op, operationIndex);
        }
        var graphId = input.Id("graphId");
        var asset = McpGraphTools.Definition(document, graphId, true);
        var graph = Subgraphs.Refresh(asset.Graph, document.Graphs);
        if (op is "edge_connect" or "edge_disconnect")
        {
            var wire = ConnectionFor(input);
            if (op == "edge_disconnect")
            {
                if (!graph.Connections.Contains(wire))
                {
                    throw new McpFailure("invalid_reference", "The exact connection is no longer present.", new { wire });
                }
                graph = GraphEdits.Disconnect(graph, wire);
            }
            else
            {
                var existing = graph.Connections.SingleOrDefault(e => e.To == wire.To && e.Input == wire.Input);
                var expected = input.Has("expected") ? ConnectionFor(input.Object("expected")) : null;
                if (existing != wire && (existing is not null && !input.Flag("replace") || expected != existing) ||
                    input.Flag("replace") && (expected is null || expected != existing))
                {
                    throw new McpFailure("port_occupied", "Inspect the input and provide replace plus its exact expected connection.",
                        new { graphId, existing });
                }
                if (existing != wire)
                {
                    var source = Node(graph, wire.From);
                    var target = Node(graph, wire.To);
                    var output = NodeInputs.Endpoints(source).SingleOrDefault(p => p.IsOutput && p.Id == wire.Output);
                    var sink = NodeInputs.Endpoints(target).SingleOrDefault(p => !p.IsOutput && p.Id == wire.Input);
                    if (output is null || sink is null || sink.Type != output.Type)
                    {
                        throw new McpFailure("invalid_reference", "Select compatible ports.", new { wire });
                    }
                    if (!GraphCompiler.Inspect(graph).ConnectionTargets((wire.From, wire.Output, true))
                            .Contains((wire.To, wire.Input, false)))
                    {
                        var vector = NodeInputs.Vectors(target).FirstOrDefault(port => port.Id == wire.Input ||
                            NodeInputs.Components(target, port).Any(p => p.Id == wire.Input));
                        if (vector is not null && graph.Connections.Any(edge => edge.To == target.Id &&
                            (wire.Input == vector.Id ? NodeInputs.Components(target, vector).Any(p => p.Id == edge.Input)
                                : edge.Input == vector.Id)))
                        {
                            throw new McpFailure("port_occupied", "Disconnect the vector or its components first.", new { wire });
                        }
                        throw new McpFailure("graph_cycle", "The connection would introduce a dependency cycle.", new { wire });
                    }
                    graph = GraphEdits.Connect(graph, wire, expected);
                }
            }
            affected.Add(wire.From);
            affected.Add(wire.To);
            results.Add(new { op, graphId, wire });
        }
        else
        {
            var node = op == "node_add" ? NewNode(document, asset, input) : Node(graph, input.Id("nodeId"));
            if (op == "node_remove")
            {
                if (node.Settings.ContainsKey("Role"))
                {
                    throw new McpFailure("read_only", "This node defines the required interface.", new { nodeId = node.Id });
                }
                foreach (var reader in graph.Nodes.Where(n => n.BlackboardInputId == node.Id))
                {
                    affected.Add(reader.Id);
                }
                graph = GraphEdits.Remove(graph, new HashSet<Guid> { node.Id });
            }
            else
            {
                node = EditNode(input, graph, node);
                if (input.Has("shaderSettings"))
                {
                    node = ShaderSettings(document, asset.Kind, node, input.Object("shaderSettings"));
                }
                if (op == "node_add")
                {
                    Register(input, node.Id);
                    graph = graph with { Nodes = [.. graph.Nodes, node] };
                }
                else
                {
                    graph = graph with { Nodes = graph.Nodes.Select(n => n.Id == node.Id ? node : n).ToArray() };
                }
            }
            affected.Add(node.Id);
            results.Add(new { op, graphId, nodeId = node.Id });
        }
        if (GraphBlackboard.Inputs(graph).GroupBy(n => n.Label, StringComparer.Ordinal).Any(g => g.Count() > 1))
        {
            throw new McpFailure("invalid_reference", "Graph inputs must have distinct labels.");
        }
        changedGraphs[graphId] = operationIndex;
        affected.Add(graphId);
        var next = GraphEdits.Replace(document, graphId, graph);
        foreach (var graphAsset in next.Graphs.Where(a => a.Graph.Nodes.Any(n => n.GraphId == graphId)))
        {
            affected.Add(graphAsset.Id);
            changedGraphs[graphAsset.Id] = operationIndex;
        }
        foreach (var effect in ProjectReferences.Sequences(document).SelectMany(ProjectReferences.Effects)
            .Where(effect => effect.GraphId == graphId))
        {
            affected.Add(effect.Id);
        }
        return next;
    }

    private ProjectDocument AddGraph(ProjectDocument document, McpEditArguments input, string op, int operationIndex)
    {
        var name = input.Text("name").Trim();
        if (name.EndsWith(".nvgraph", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^8].Trim();
        }
        var folder = AssetFolders.RelativePath(document, input.MaybeId("folderId") ?? AssetFolders.Root);
        var path = TimelineFiles.RelativeName(folder, name, ".nvgraph");
        if (document.Graphs.Any(g => g.Name.Equals(name, StringComparison.OrdinalIgnoreCase) ||
            g.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
        {
            throw McpInputs.Invalid("name");
        }
        Guid? nodeId = null;
        GraphAsset asset;
        if (op == "graph_extract")
        {
            var owner = McpGraphTools.Definition(document, input.Id("graphId"), true);
            var graph = Subgraphs.Refresh(owner.Graph, document.Graphs);
            var ids = input.Get("nodeIds");
            if (ids.ValueKind != JsonValueKind.Array || ids.GetArrayLength() == 0)
            {
                throw McpInputs.Invalid("nodeIds");
            }
            var selection = ids.EnumerateArray().Select(item => input.Resolve(item, "nodeIds")).ToHashSet();
            if (selection.Count != ids.GetArrayLength() || !selection.IsSubsetOf(graph.Nodes.Select(node => node.Id)))
            {
                throw McpInputs.Invalid("nodeIds");
            }
            var extracted = SubgraphExtraction.Extract(graph, selection, name, owner.Kind);
            asset = extracted.Asset;
            nodeId = extracted.Instance.Id;
            affected.UnionWith(selection);
            affected.Add(nodeId.Value);
            affected.Add(owner.Id);
            changedGraphs[owner.Id] = operationIndex;
            document = document with { Graphs = [.. document.Graphs, asset with { Path = path }] };
            document = GraphEdits.Replace(document, owner.Id, extracted.Parent);
        }
        else
        {
            if (input.Has("sourceGraphId") == input.Has("kind"))
            {
                throw McpInputs.Invalid("kind");
            }
            if (input.Has("kind") && input.Kind<GraphKind>("kind") is GraphKind.Subgraph or GraphKind.ShaderSubgraph)
            {
                throw McpInputs.Invalid("kind");
            }
            asset = input.Has("sourceGraphId")
                ? EffectGraphs.Copy(McpGraphTools.Definition(document, input.Id("sourceGraphId")), name)
                : EffectGraphs.Create(input.Kind<GraphKind>("kind"), name);
            document = document with { Graphs = [.. document.Graphs, asset with { Path = path }] };
        }
        changedGraphs.Add(asset.Id, operationIndex);
        results.Add(new { op, graphId = Register(input, asset.Id), asset.Name, asset.Kind, path, nodeId });
        return ScriptAssets.Normalize(document);
    }

    private static void ValidateGraph(ProjectDocument document, Guid id)
    {
        var definition = McpGraphTools.Definition(document, id, true);
        Subgraphs.ValidateReferences(definition.Graph, document.Graphs, definition);
        var inspection = GraphCompiler.Inspect(definition.Graph);
        if (inspection.Errors.Count != 0)
        {
            throw new McpFailure("invalid_graph", "Correct graph errors before applying the batch.",
                new { graphId = id, inspection.Errors, inspection.InvalidNodes });
        }
        var mounted = ProjectReferences.Sequences(document).SelectMany(ProjectReferences.Effects)
            .Any(effect => effect.GraphId == definition.Id);
        if (!mounted && Subgraphs.IsReferenceOnly(definition))
        {
            if (GraphModes.IsShader(definition.Kind))
            {
                ShaderGraphs.ValidateSubgraph(definition, Source, document.Graphs);
            }
            return;
        }
        switch (definition.Kind)
        {
            case GraphKind.Subgraph:
                break;
            case GraphKind.Vfx:
                _ = VfxGraphs.Compile(definition, document.Graphs);
                break;
            case GraphKind.Property:
            case GraphKind.Script:
                _ = LogicGraphs.Compile(definition, document.Graphs);
                break;
            case GraphKind.Shader:
                _ = ShaderGraphs.Compile(definition, Source, document.Graphs);
                break;
            case GraphKind.ShaderSubgraph:
                ShaderGraphs.ValidateSubgraph(definition, Source, document.Graphs);
                break;
            default:
                _ = EffectGraphs.Compile<object>(definition, document.Graphs);
                break;
        }

        string Source(Guid script) => ShaderSource(document, script);
    }

    private static Connection ConnectionFor(McpEditArguments input) =>
        new(input.Id("from"), input.Text("output"), input.Id("to"), input.Text("input"));

    private static VisualNode Node(NodeGraph graph, Guid id) =>
        graph.Nodes.SingleOrDefault(n => n.Id == id) ?? throw Missing("nodeId", id);

    private static VisualNode NewNode(ProjectDocument document, GraphAsset owner, McpEditArguments input)
    {
        var kind = input.Text("kind");
        var x = input.Has("x") ? input.Number("x") : 0;
        var y = input.Has("y") ? input.Number("y") : 0;
        if (!GraphModes.Supports(owner.Kind, kind))
        {
            throw new McpFailure("invalid_reference", "This node is unavailable in the selected graph mode.",
                new { kind, graphKind = owner.Kind });
        }
        if (input.Has("scriptId"))
        {
            var id = input.Id("scriptId");
            var script = document.Scripts.SingleOrDefault(s => s.Id == id && s.Kind == kind && s.IsNode && !s.Missing)
                ?? throw Missing("scriptId", id);
            return script.AsNode() with { Id = Guid.NewGuid(), X = x, Y = y };
        }
        if (kind == "Subgraph")
        {
            var definitionId = input.Id("definitionId");
            var child = document.Graphs.SingleOrDefault(graph => graph.Id == definitionId)
                ?? throw Missing("definitionId", definitionId);
            var node = Subgraphs.Instance(child, x, y);
            try
            {
                Subgraphs.ValidateReferences(new([node], []), document.Graphs, owner);
            }
            catch (InvalidDataException error)
            {
                throw new McpFailure(error.Data["Cycle"] is true ? "graph_cycle" : "invalid_reference",
                    error.Message, new { definitionId = child.Id, graphId = owner.Id });
            }
            return node;
        }
        if (kind == "BlackboardRead")
        {
            return GraphBlackboard.Read(Node(owner.Graph, input.Id("inputId")), x, y);
        }
        if (kind is "GraphInput" or "GraphOutput")
        {
            var type = input.Text("portType");
            var isInput = kind == "GraphInput";
            if (isInput ? !GraphModes.InputTypes(owner.Kind).Contains(type) :
                !GraphModes.OutputTypes(owner.Kind).Contains(type))
            {
                throw McpInputs.Invalid("portType");
            }
            var label = input.Text("label");
            return isInput ? GraphModes.Input(label, type, x, y) : GraphModes.Output(label, type, x, y);
        }
        if (!McpGraphTools.CanCreate(owner.Kind, kind))
        {
            throw new McpFailure("invalid_reference", "Only built-in nodes and existing project definitions can be used.",
                new { kind });
        }
        var builtIn = NodeCatalog.Create(kind, x, y);
        if (kind is "SetVariable" or "GetVariable" && input.Optional("portType") is { } variableType)
        {
            if (!LogicGraphs.Types.Contains(variableType) || !GraphModes.InputTypes(owner.Kind).Contains(variableType))
            {
                throw McpInputs.Invalid("portType");
            }
            return NodeInputs.WithVariableType(builtIn, variableType);
        }
        return builtIn;
    }

    private static VisualNode EditNode(McpEditArguments input, NodeGraph graph, VisualNode node)
    {
        var label = input.Optional("label") ?? node.Label;
        node = node with
        {
            X = input.Has("x") ? input.Number("x") : node.X, Y = input.Has("y") ? input.Number("y") : node.Y,
            Label = label, Collapsed = input.Flag("collapsed", node.Collapsed)
        };
        if (node.Kind is "GraphInput" or "GraphOutput")
        {
            var port = node.Ports.Single() with { Name = label };
            if (input.Has("defaultValue"))
            {
                if (node.Kind != "GraphInput" || node.Settings.ContainsKey("Role"))
                {
                    throw McpInputs.Invalid("defaultValue");
                }
                var value = input.Value("defaultValue");
                if (port.Type is "Vector3" or "Vector4" && value.Count == LogicGraphs.Width(port.Type))
                {
                    var text = GraphInputDefaults.Format(value);
                    var updated = node with { Ports = [port], Settings = new(node.Settings) { ["Default"] = text } };
                    return GraphInputDefaults.TryGet(updated, out _) ? updated : throw McpInputs.Invalid("defaultValue");
                }
                port = (port.Type, value.Count) switch
                {
                    ("Number", 1) => port with { DefaultValue = value.X },
                    ("Vector2", 2) => port with { VectorDefaultValue = value.Vector },
                    _ => throw McpInputs.Invalid("defaultValue")
                };
            }
            return node with { Ports = [port] };
        }
        if (input.Has("defaultValue"))
        {
            throw McpInputs.Invalid("defaultValue");
        }
        if (input.Optional("operation") is { } operation)
        {
            if (!NodeInputs.Operations(node.Kind).ContainsKey(operation))
            {
                throw McpInputs.Invalid("operation");
            }
            node = node with { Settings = new(node.Settings) { ["Operation"] = operation } };
        }
        if (input.Optional("variable") is { } name)
        {
            if (!NodeInputs.HasName(node.Kind))
            {
                throw McpInputs.Invalid("variable");
            }
            node = node with { Settings = new(node.Settings) { ["Name"] = name } };
        }
        if (input.Has("values"))
        {
            var values = input.Object("values");
            foreach (var entry in values.Data.EnumerateObject())
            {
                var port = NodeInputs.Endpoints(node).SingleOrDefault(p => !p.IsOutput && p.Id == entry.Name)
                    ?? throw McpInputs.Invalid(entry.Name);
                var vector = NodeInputs.Vectors(node).FirstOrDefault(v => v.Id == port.Id ||
                    NodeInputs.Components(node, v).Any(c => c.Id == port.Id));
                if (graph.Connections.Any(c => c.To == node.Id && (c.Input == port.Id ||
                        vector is not null && (c.Input == vector.Id || vector.Id == port.Id &&
                            NodeInputs.Components(node, vector).Any(axis => c.Input == axis.Id)))))
                {
                    throw new McpFailure("port_occupied", "Disconnect this input first.", new { port.Id, nodeId = node.Id });
                }
                var value = values.Value(entry.Name);
                node = (port.Type, value.Count) switch
                {
                    ("Number", 1) when !(value.X < port.Minimum || value.X > port.Maximum) =>
                        NodeInputs.WithValue(node, entry.Name, value.X.ToString("R", CultureInfo.InvariantCulture)),
                    ("Vector2", 2) => NodeInputs.WithVector(node, entry.Name, value.Vector),
                    ("Vector3", 3) or ("Vector4", 4) when NodeInputs.SupportsChannels(node, port) =>
                        NodeInputs.WithChannels(node, entry.Name, GraphInputDefaults.Format(value)),
                    _ => throw McpInputs.Invalid(entry.Name)
                };
            }
        }
        return node;
    }
}
