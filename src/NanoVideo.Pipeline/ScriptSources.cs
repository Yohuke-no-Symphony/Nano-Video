using System.Collections.Frozen;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;

namespace NanoVideo.Pipeline;

internal static class ScriptSources
{
    // Snapshots pin shipped shaders as graph content. Match exact sources so modified copies still require trust.
    private static readonly FrozenSet<string> bundledShaders = GraphPresets.All
        .SelectMany(graph => graph.Graph.Nodes).Where(node => node.Kind == "Shader").Select(node => node.Source)
        .Append(NodeCatalog.Create("Shader", 0, 0).Source).ToFrozenSet(StringComparer.Ordinal);

    internal static IEnumerable<string> Enumerate(NodeGraph? graph)
    {
        if (graph is null)
        {
            yield break;
        }
        foreach (var node in graph.Nodes)
        {
            if (node.Kind is "Code" or "Draw" ||
                node.Kind == "Shader" && !bundledShaders.Contains(node.Source))
            {
                yield return node.Source;
            }
        }
    }

    internal static IEnumerable<string> Enumerate(ProjectDocument document)
    {
        // Invalid definitions cannot bypass authorization or prevent the editor opening to repair them.
        HashSet<Guid> runtime;
        try
        {
            runtime = ScriptAssemblyPlan.RuntimeScripts(document);
        }
        catch (Exception error) when (error is InvalidDataException or System.Text.Json.JsonException)
        {
            runtime = document.Scripts.Where(s => !s.IsEditorOnly).Select(s => s.Id).ToHashSet();
        }
        return document.Scripts.Where(s => s.Kind == "Shader" ? !bundledShaders.Contains(s.Source) : runtime.Contains(s.Id))
            .Select(s => s.Source).Concat(document.Graphs.SelectMany(g => Enumerate(g.Graph)))
            .Concat(Enumerate(document.Graph)).Distinct();
    }
}
