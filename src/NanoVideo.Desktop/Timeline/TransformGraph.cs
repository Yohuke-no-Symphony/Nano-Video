using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Timeline;

internal static class TransformGraph
{
    public static GraphAsset Create(ProjectDocument document)
    {
        var transform = NodeCatalog.Create("Transform", 360, 80);
        var input = Subgraphs.Port(true, UiLanguage.Get("SequenceLayer"), "Layer", 30, 80) with
        {
            Settings = new() { ["Role"] = "A" }
        };
        var output = Subgraphs.Port(false, UiLanguage.Get("SequenceLayer"), "Layer", 670, 80);
        List<VisualNode> nodes = [input, transform, output];
        List<Connection> edges = [new(input.Id, "value", transform.Id, "input"),
            new(transform.Id, "layer", output.Id, "value")];
        foreach (var port in transform.Ports.Where(p => !p.IsOutput && p.Type is "Number" or "Vector2"))
        {
            var name = NodeLabels.Port(transform, port);
            var y = 80 + 132 * (nodes.Count - 2);
            var source = port.Type == "Vector2"
                ? Subgraphs.Port(true, name, port.Type, 30, y, port.Id == "pivot"
                    ? new Vector2(document.Width * .5, document.Height * .5) : port.VectorDefaultValue ?? default)
                : Subgraphs.Port(true, name, port.Type, 30, y, NodeInputs.Value(transform, port.Id));
            nodes.Add(source);
            edges.Add(new(source.Id, "value", transform.Id, port.Id));
        }
        var title = UiLanguage.Get("SequenceLayerTransform");
        var index = 1;
        while (document.Graphs.Any(g => g.Name == $"{title} {index}"))
        {
            index++;
        }
        return new(Guid.NewGuid(), $"{title} {index}", new([.. nodes], [.. edges])) { Kind = GraphKind.Filter };
    }
}
