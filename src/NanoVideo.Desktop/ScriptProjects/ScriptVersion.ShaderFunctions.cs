using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Rendering;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed partial record ScriptVersion
{
    private GraphAsset[] ShaderDefinitions { get; init; } = [];

    internal static bool RequiresCompilation(ProjectDocument document) => document.Scripts.Length > 0 ||
        document.Resources.Any(r => r.Extension is ".asmdef" or ".asmref") ||
        document.Graphs.Any(graph => graph.Kind is GraphKind.Shader or GraphKind.ShaderSubgraph &&
            graph.Graph.Nodes.Any(node => node.Kind == "ShaderFunction"));

    internal Dictionary<Guid, Dictionary<Guid, string>> InlineFunctions() =>
        ShaderDefinitions.Where(graph => graph.Graph.Nodes.Any(node => node.Kind == "ShaderFunction" && node.ScriptId is null))
            .ToDictionary(graph => graph.Id, graph => graph.Graph.Nodes
                .Where(node => node.Kind == "ShaderFunction" && node.ScriptId is null)
                .ToDictionary(node => node.Id, node => node.Source));

    internal static GraphAsset[] RestoreFunctions(GraphAsset[] graphs,
        Dictionary<Guid, Dictionary<Guid, string>>? functions)
    {
        if (functions is not { Count: > 0 })
        {
            return graphs;
        }
        return graphs.Select(graph =>
        {
            if (graph.Kind is not (GraphKind.Shader or GraphKind.ShaderSubgraph) ||
                !functions.TryGetValue(graph.Id, out var saved) || saved is null)
            {
                return graph;
            }
            var nodes = graph.Graph.Nodes.Select(node =>
                node.Kind == "ShaderFunction" && node.ScriptId is null && saved.TryGetValue(node.Id, out var code)
                    && !string.IsNullOrWhiteSpace(code) ? node with { Source = code } : node).ToArray();
            return graph with { Graph = graph.Graph with { Nodes = nodes } };
        }).ToArray();
    }

    private static GraphAsset[] FunctionGraphs(IReadOnlyList<GraphAsset> graphs)
    {
        var shaders = graphs.Where(graph => graph.Kind is GraphKind.Shader or GraphKind.ShaderSubgraph).ToArray();
        return shaders.Any(graph => graph.Graph.Nodes.Any(node => node.Kind == "ShaderFunction")) ? shaders : [];
    }

    private static void CheckFunctions(GraphAsset[] graphs, ScriptAsset[] scripts, ProjectResource[] resources,
        ShaderVariant[] variants, List<ScriptDiagnostic> errors, Dictionary<ScriptDiagnostic, Guid> owners,
        CancellationToken token)
    {
        if (graphs.Length == 0)
        {
            return;
        }
        var compiled = new HashSet<Guid>();
        var sources = new Dictionary<Guid, string>();
        string Source(Guid id)
        {
            token.ThrowIfCancellationRequested();
            if (!sources.TryGetValue(id, out var code))
            {
                var asset = scripts.FirstOrDefault(item => item.Id == id && item.Kind == "Shader" && !item.Missing)
                    ?? throw new InvalidDataException(UiLanguage.Get("MissingSource"));
                code = ShaderIncludes.Expand(resources, asset.Path ?? "", asset.Source);
                sources.Add(id, code);
            }
            return code;
        }

        void Report(Exception error, Guid owner, Guid? fallback = null)
        {
            var id = error.Data["ScriptId"] is Guid script ? script : fallback;
            var item = scripts.FirstOrDefault(s => s.Id == id);
            var diagnostic = ShaderDiagnostic.Parse(error.Message, item, resources, scripts);
            errors.Add(diagnostic);
            owners.Add(diagnostic, owner);
        }

        foreach (var graph in graphs.Where(graph => graph.Kind == GraphKind.Shader && !Subgraphs.IsReferenceOnly(graph)))
        {
            token.ThrowIfCancellationRequested();
            ShaderGraphProgram program;
            try
            {
                var children = GraphReferences.Resolve(graph.Graph, graphs, graph);
                var active = children.Prepend(graph).SelectMany(child => child.Graph.Nodes)
                    .Where(node => node.Kind == "ShaderFunction").ToArray();
                if (active.Length == 0)
                {
                    continue;
                }
                compiled.UnionWith(active.Select(node => node.Id));
                program = ShaderGraphs.Compile(graph, Source, graphs);
            }
            catch (Exception error) when (error is InvalidDataException or ArgumentException or InvalidOperationException)
            {
                Report(error, graph.Id);
                continue;
            }

            // Check the same entry point, stage and keywords as playback. Signatures alone miss type and symbol errors inside functions.
            var groups = variants.Where(variant => variant.ShaderId == graph.Id)
                .DefaultIfEmpty(new(graph.Id, graph.Id, "PSMain", null, null, "[]")).GroupBy(variant => variant.Keywords);
            foreach (var group in groups)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var asset = program.Material with { Keywords = JsonSerializer.Deserialize<string[]>(group.Key)! };
                    using var material = new MaterialProgram(asset, id => program.Sources[id]);
                }
                catch (Exception error) when (error is InvalidDataException or ArgumentException or InvalidOperationException)
                {
                    foreach (var variant in group)
                    {
                        Report(error, variant.MaterialId);
                    }
                }
            }
        }

        // Check unconnected libraries with a separate DXC entry point so source files need no PSMain.
        foreach (var graph in graphs)
        {
            foreach (var node in graph.Graph.Nodes.Where(node => node.Kind == "ShaderFunction" && !compiled.Contains(node.Id)))
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    var code = node.ScriptId is { } id ? Source(id) : node.Source;
                    var function = ShaderGraphs.Function(node, code, node.Settings.GetValueOrDefault("Function", ""));
                    if (!node.Ports.Select(p => (p.Id, p.Type, p.IsOutput))
                        .SequenceEqual(function.Ports.Select(p => (p.Id, p.Type, p.IsOutput))))
                    {
                        throw new InvalidDataException(UiLanguage.Format("ShaderFunctionSignature", node.Label));
                    }
                    var check = code + "\nfloat4 nv_CheckFunction() : SV_Target { return 0; }";
                    using var pass = new RuntimeEffectPass(check, "nv_CheckFunction");
                }
                catch (Exception error) when (error is InvalidDataException or ArgumentException or InvalidOperationException)
                {
                    Report(error, graph.Id, node.ScriptId);
                }
            }
        }
    }
}
