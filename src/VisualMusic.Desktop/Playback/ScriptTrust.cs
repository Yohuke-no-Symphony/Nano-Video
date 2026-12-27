using VisualMusic.Core.Graph;
using VisualMusic.Graph;

namespace VisualMusic.Desktop.Playback;

internal sealed class ScriptTrust
{
    private HashSet<string> allowed = new(StringComparer.Ordinal);

    internal static IEnumerable<string> Sources(NodeGraph? graph)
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

    public void Allow(NodeGraph? graph) => allowed = Sources(graph).ToHashSet(StringComparer.Ordinal);
    public bool Allows(NodeGraph? graph) => Sources(graph).All(allowed.Contains);
}
