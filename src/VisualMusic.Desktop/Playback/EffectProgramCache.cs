using System.Runtime.CompilerServices;
using SkiaSharp;
using VisualMusic.Core.Graph;
using VisualMusic.Graph;

namespace VisualMusic.Desktop.Playback;

internal sealed class EffectProgramCache
{
    private static readonly ConditionalWeakTable<GraphAsset, EffectProgramCache> programs = new();
    private GraphAsset[] dependencies = [];
    private FlowProgram<Action<SKCanvas>>? program;

    public static FlowProgram<Action<SKCanvas>> Resolve(GraphAsset graph, GraphAsset[] definitions)
    {
        var cache = programs.GetValue(graph, _ => new());
        lock (cache)
        {
            var children = GraphReferences.Resolve(graph.Graph, definitions, graph);
            if (cache.program is null || !cache.dependencies.SequenceEqual(children, ReferenceEqualityComparer.Instance))
            {
                cache.program = EffectGraphs.Compile<Action<SKCanvas>>(graph, definitions);
                cache.dependencies = children;
            }
            return cache.program;
        }
    }
}
