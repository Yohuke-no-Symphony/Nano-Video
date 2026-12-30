using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Automation;

internal static class McpGraphTools
{
    private static bool IsPreset(GraphAsset graph) => GraphPresets.All.Any(item => item.Id == graph.Id);

    public static GraphAsset Definition(ProjectDocument document, Guid graphId, bool write = false)
    {
        var asset = document.Graphs.SingleOrDefault(g => g.Id == graphId);
        if (asset is not null)
        {
            return asset;
        }
        if (GraphPresets.All.FirstOrDefault(g => g.Id == graphId) is not { } preset)
        {
            throw new McpFailure("invalid_reference", "Unknown graph.", new { graphId });
        }
        return write ? throw new McpFailure("read_only", "Use graph_add with sourceGraphId to edit a copy.", new { graphId })
            : GraphPresets.Localize(preset);
    }

    public static bool CanCreate(GraphKind mode, string kind) => NodeCatalog.Kinds.ContainsKey(kind) &&
        kind is not ("Output" or "Code" or "Draw" or "Shader" or "GraphInput" or "GraphOutput" or "Subgraph" or "BlackboardRead")
        && GraphModes.Supports(mode, kind);

    public static bool MultiOutput(GraphKind mode) =>
        mode is GraphKind.Subgraph or GraphKind.ShaderSubgraph or GraphKind.Property or GraphKind.Script;

    public static Task<object> ReadAsync(McpCall call)
    {
        var args = new McpEditArguments(call.Args);
        var document = call.Studio.Document;
        var all = document.Graphs.Concat(GraphPresets.All.Select(GraphPresets.Localize));
        var effects = ProjectReferences.Sequences(document).SelectMany(ProjectReferences.Effects).ToLookup(e => e.GraphId);
        var nodes = document.Graphs.SelectMany(g => g.Graph.Nodes).Where(n => n.GraphId.HasValue).ToLookup(n => n.GraphId);
        if (call.Name == "list_graphs")
        {
            var filter = args.Has("kind") ? args.Kind<GraphKind>("kind") : (GraphKind?)null;
            return Task.FromResult(call.Page(all.Where(g => filter is null || g.Kind == filter).Select(g => new
            {
                graphId = g.Id, g.Name, g.Path, g.Kind, scope = "project", readOnly = IsPreset(g),
                references = effects[g.Id].Count() + nodes[g.Id].Count(), reusableEffect = g.Definition is not null
            }), "graphs"));
        }
        var asset = Definition(document, args.Id("graphId"));
        var graph = Subgraphs.Refresh(asset.Graph, document.Graphs);
        if (call.Name == "list_node_types")
        {
            var stage = args.Has("stage") ? args.Kind<ShaderGraphStage>("stage") : (ShaderGraphStage?)null;
            if (stage.HasValue && (!GraphModes.IsShader(asset.Kind) ||
                (asset.Kind == GraphKind.ShaderSubgraph) != (stage == ShaderGraphStage.Subgraph)))
            {
                throw McpInputs.Invalid("stage");
            }
            return Task.FromResult(call.Page(Available(document, asset, stage), "types"));
        }
        var inspection = GraphCompiler.Inspect(graph);
        if (call.Name == "list_connection_targets")
        {
            var node = args.Id("nodeId");
            var port = args.Text("port");
            var output = args.Flag("isOutput", true);
            if (!graph.Nodes.Where(n => n.Id == node).SelectMany(NodeInputs.Endpoints)
                .Any(p => p.Id == port && p.IsOutput == output))
            {
                throw new McpFailure("invalid_reference", "Unknown source endpoint.", new { nodeId = node, port, output });
            }
            var targets = inspection.ConnectionTargets((node, port, output)).OrderBy(t => t.Node)
                .ThenBy(t => t.Port, StringComparer.Ordinal).Select(t =>
                {
                    var existing = graph.Connections.SingleOrDefault(e => output
                        ? e.To == t.Node && e.Input == t.Port : e.To == node && e.Input == port);
                    return new { nodeId = t.Node, port = t.Port, isOutput = t.Output, existing, requiresReplace = existing is not null };
                });
            return Task.FromResult(call.Page(targets, "targets"));
        }
        return Task.FromResult<object>(new
        {
            graphId = asset.Id, asset.Name, asset.Kind, asset.Path, readOnly = IsPreset(asset),
            nodes = graph.Nodes.Select(n => new
            {
                nodeId = n.Id, n.Kind, n.Label, n.X, n.Y, n.Gain, n.Color, n.Settings, n.AssetId, n.ScriptId, n.MaterialId,
                definitionId = n.GraphId, ports = NodeInputs.Endpoints(n), n.Collapsed
            }), graph.Connections, inputs = GraphBlackboard.Inputs(graph).Select(n => new
            {
                nodeId = n.Id, n.Label, port = n.Ports[0],
                field = (n.Ports[0].Type is "Layer" or "Audio" or "Notes" or "Texture2D" ? "Bindings." : "") + n.Id.ToString("N")
            }),
            outputs = graph.Nodes.Where(n => n.Kind == "GraphOutput")
                .Select(n => new { nodeId = n.Id, output = n.Id.ToString("N"), n.Label, port = n.Ports[0] }),
            effectPorts = asset.Definition?.Ports.Select(port => new
            {
                port.Id, port.Label, port.Kind, port.Target,
                field = (port.Kind == LayerEffectPortKind.Value ? "" : "Bindings.") + port.Id.ToString("N")
            }),
            diagnostics = inspection.Errors, inspection.InvalidConnections, inspection.InvalidNodes
        });
    }

    private static IEnumerable<object> Available(ProjectDocument document, GraphAsset owner, ShaderGraphStage? stage)
    {
        if (IsPreset(owner))
        {
            yield break;
        }
        var kinds = stage.HasValue ? ShaderGraphs.ForStage(stage.Value) : NodeCatalog.Kinds.Keys.AsEnumerable();
        foreach (var kind in kinds.Where(k => CanCreate(owner.Kind, k)).Order(StringComparer.Ordinal))
        {
            var node = NodeCatalog.Create(kind, 0, 0);
            yield return new { kind, node.Label, ports = NodeInputs.Endpoints(node), operations = NodeInputs.Operations(kind).Keys };
        }
        foreach (var graph in document.Graphs.Where(g => g.Kind == GraphModes.ChildKind(owner.Kind) && g.Id != owner.Id &&
                     GraphModes.Supports(owner.Kind, "Subgraph")))
        {
            VisualNode instance;
            try
            {
                instance = Subgraphs.Instance(graph, 0, 0);
                Subgraphs.ValidateReferences(new([instance], []), document.Graphs, owner);
            }
            catch (InvalidDataException)
            {
                continue;
            }
            yield return new { kind = "Subgraph", definitionId = graph.Id, graph.Name, ports = NodeInputs.Endpoints(instance) };
        }
        foreach (var script in document.Scripts.Where(s => s.IsNode && !s.Missing && GraphModes.Supports(owner.Kind, s.Kind)))
        {
            yield return new { kind = script.Kind, scriptId = script.Id, script.Label, script.Ports };
        }
        yield return new { kind = "GraphInput", portTypes = GraphModes.InputTypes(owner.Kind) };
        if (MultiOutput(owner.Kind))
        {
            yield return new { kind = "GraphOutput", portTypes = GraphModes.OutputTypes(owner.Kind) };
        }
        foreach (var input in GraphBlackboard.Inputs(owner.Graph))
        {
            yield return new { kind = "BlackboardRead", inputId = input.Id, input.Label, input.Ports };
        }
    }
}
