using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Automation;

internal static class McpGraphTools
{
    public static GraphAsset Definition(ProjectDocument document, Guid graphId, bool write = false)
    {
        var asset = document.Graphs.SingleOrDefault(g => g.Id == graphId);
        if (asset is not null)
        {
            return asset;
        }
        if (TransitionPresets.All.FirstOrDefault(g => g.Id == graphId) is not { } preset)
        {
            throw new McpFailure("invalid_reference", "Unknown graph.", new { graphId });
        }
        return write ? throw new McpFailure("read_only", "Built-in transitions cannot be edited.", new { graphId }) : preset;
    }

    public static bool CanCreate(string kind) => NodeCatalog.Kinds.ContainsKey(kind) &&
        kind is not ("Output" or "Code" or "Draw" or "Shader");

    public static IEnumerable<string> InputTypes(GraphKind kind) =>
        kind == GraphKind.Subgraph ? Subgraphs.Types : Subgraphs.Types.Where(t => t is not ("Series" or "Material"));

    public static Task<object> ReadAsync(McpCall call)
    {
        var args = new McpEditArguments(call.Args);
        var document = call.Studio.Document;
        var all = document.Graphs.Concat(TransitionPresets.All).ToArray();
        var effects = ProjectReferences.Sequences(document).SelectMany(ProjectReferences.Effects).ToLookup(e => e.GraphId);
        var nodes = document.Graphs.SelectMany(g => g.Graph.Nodes).Where(n => n.GraphId.HasValue).ToLookup(n => n.GraphId);
        if (call.Name == "list_graphs")
        {
            var filter = args.Has("kind") ? args.Kind<GraphKind>("kind") : (GraphKind?)null;
            return Task.FromResult(call.Page(all.Where(g => filter is null || g.Kind == filter).Select(g => new
            {
                graphId = g.Id, g.Name, g.Path, g.Kind, scope = "project", readOnly = TransitionPresets.NameId(g) is not null,
                references = effects[g.Id].Count() + nodes[g.Id].Count(), reusableEffect = g.Definition is not null
            }), "graphs"));
        }
        var asset = Definition(document, args.Id("graphId"));
        var graph = Subgraphs.Refresh(asset.Graph, document.Graphs);
        if (call.Name == "list_node_types")
        {
            return Task.FromResult(call.Page(Available(document, asset), "types"));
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
            graphId = asset.Id, asset.Name, asset.Kind, asset.Path, readOnly = TransitionPresets.NameId(asset) is not null,
            nodes = graph.Nodes.Select(n => new
            {
                nodeId = n.Id, n.Kind, n.Label, n.X, n.Y, n.Gain, n.Color, n.Settings, n.AssetId, n.ScriptId, n.MaterialId,
                definitionId = n.GraphId, ports = NodeInputs.Endpoints(n), n.Collapsed
            }), graph.Connections, inputs = GraphBlackboard.Inputs(graph).Select(n => new { nodeId = n.Id, n.Label, port = n.Ports[0] }),
            effectPorts = asset.Definition?.Ports.Select(port => new
            {
                port.Id, port.Label, port.Kind, port.Target,
                field = (port.Kind == LayerEffectPortKind.Value ? "" : "Bindings.") + port.Id.ToString("N")
            }),
            diagnostics = inspection.Errors, inspection.InvalidConnections, inspection.InvalidNodes
        });
    }

    private static IEnumerable<object> Available(ProjectDocument document, GraphAsset owner)
    {
        if (TransitionPresets.NameId(owner) is not null)
        {
            yield break;
        }
        foreach (var kind in NodeCatalog.Kinds.Keys.Where(CanCreate).Order(StringComparer.Ordinal))
        {
            var node = NodeCatalog.Create(kind, 0, 0);
            yield return new { kind, node.Label, ports = NodeInputs.Endpoints(node), operations = NodeInputs.Operations(kind).Keys };
        }
        foreach (var graph in document.Graphs.Where(g => g.Kind == GraphKind.Subgraph && g.Id != owner.Id))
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
        foreach (var script in document.Scripts.Where(s => s.IsNode))
        {
            yield return new { kind = script.Kind, scriptId = script.Id, script.Label, script.Ports };
        }
        yield return new { kind = "GraphInput", portTypes = InputTypes(owner.Kind) };
        if (owner.Kind == GraphKind.Subgraph)
        {
            yield return new { kind = "GraphOutput", portTypes = Subgraphs.Types };
        }
        foreach (var input in GraphBlackboard.Inputs(owner.Graph))
        {
            yield return new { kind = "BlackboardRead", inputId = input.Id, input.Label, input.Ports };
        }
    }
}
