using NanoVideo.Core.Graph;
using NanoVideo.Graph;

namespace NanoVideo.Graph.Tests;

public sealed class ShaderExtractionTests
{
    [Fact]
    public void ExtractedTextureSampleCanBeCompiledWithoutMovingAnOutputStage()
    {
        var graph = ShaderGraphs.Create("Shader");
        var sample = graph.Graph.Nodes.Single(n => n.Kind == "ShaderSample");
        var (child, parent, instance) = SubgraphExtraction.Extract(graph.Graph, new HashSet<Guid> { sample.Id },
            "Texture", graph.Kind);
        Assert.Equal(GraphKind.ShaderSubgraph, child.Kind);
        Assert.Contains(instance.Ports, port => !port.IsOutput && port.Type == "Texture2D");
        Assert.Contains(instance.Ports, port => port.IsOutput && port.Type == "Vector4");
        ShaderGraphs.ValidateSubgraph(child);
        ShaderGraphs.Compile(graph with { Graph = parent }, definitions: [child]);
        var output = graph.Graph.Nodes.Single(n => n.Kind == "ShaderPixel");
        Assert.Throws<InvalidDataException>(() => SubgraphExtraction.Extract(graph.Graph,
            new HashSet<Guid> { output.Id }, "Invalid", GraphKind.Shader));
    }
}
