using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Graph;

namespace VisualMusic.Desktop.Ui.Tests;

internal static class GeneratorFixture
{
    public static ProjectDocument Attach(ProjectDocument project, NodeGraph graph, double duration = 12)
    {
        var sink = graph.Nodes.Single(n => n.Kind == "Output");
        var output = Subgraphs.Port(false, "输出", "Layer", sink.X, sink.Y) with { Id = sink.Id };
        var nodes = graph.Nodes.Select(n => n.Id == sink.Id ? output : n).ToArray();
        var edges = graph.Connections.Select(c => c.To == sink.Id ? c with { Input = "value" } : c).ToArray();
        var asset = new GraphAsset(Guid.NewGuid(), "生成画面", new(nodes, edges)) { Kind = GraphKind.Generator };
        var clip = new Clip(Guid.NewGuid(), "生成画面", ClipKind.Effect, 0, duration)
        {
            Generator = new(Guid.NewGuid(), asset.Id)
        };
        var layer = new Track(Guid.NewGuid(), "特效", TrackKind.Visual) { Clips = [clip] };
        return project with
        {
            Graphs = [.. project.Graphs, asset],
            Sequence = project.Sequence with { Tracks = [layer, .. project.Sequence.Tracks] }
        };
    }
}
