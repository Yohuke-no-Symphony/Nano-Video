using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;

namespace NanoVideo.Pipeline;

internal static class ScriptSources
{
    internal static IEnumerable<string> Enumerate(NodeGraph? graph)
    {
        if (graph is null)
        {
            yield break;
        }
        foreach (var node in graph.Nodes)
        {
            if (node.Kind is "Code" or "Draw" ||
                node.Kind == "Shader" && node.Source != NodeCatalog.Create("Shader", 0, 0).Source)
            {
                yield return node.Source;
            }
        }
    }

    internal static IEnumerable<string> Enumerate(ProjectDocument document)
    {
        return document.Scripts.Where(s => s.Kind != "Shader" || s.Source != NodeCatalog.Create("Shader", 0, 0).Source)
            .Select(s => s.Source).Concat(document.Graphs.SelectMany(g => Enumerate(g.Graph)))
            .Concat(Enumerate(document.Graph)).Distinct();
    }
}
