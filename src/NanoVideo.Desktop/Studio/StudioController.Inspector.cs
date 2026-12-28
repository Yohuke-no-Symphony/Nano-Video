using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void Section(string icon, UiLabel title, Control? action = null, Panel? panel = null)
    {
        panel ??= properties;
        var heading = WorkbenchIcon.Caption(icon, title);
        heading.Children.OfType<TextBlock>().Single().FontWeight = FontWeight.SemiBold;
        var top = new Grid { ColumnDefinitions = new("*,Auto"), Children = { heading }, MinHeight = 23 };
        if (action is not null)
        {
            Grid.SetColumn(action, 1);
            top.Children.Add(action);
        }
        panel.Children.Add(new Border
        {
            BorderThickness = new(0, panel.Children.Count == 0 ? 0 : 1, 0, 0),
            BorderBrush = Brush.Parse("#363A3E"), Margin = new(0, 3, 0, 0), Padding = new(0, 4, 0, 0), Child = top
        });
    }

    private void ProjectOverview()
    {
        Section("Screen", UiLanguage.Resource("InspectorCanvas"), WorkbenchIcon.Button("Export", "VideoExport", () => _ = RunAsync(ExportAsync)));
        properties.Children.AddRange([
            new InspectorRow(UiLanguage.Resource("InspectorProject"), Document.Name),
            new InspectorRow(UiLanguage.Resource("InspectorSize"), model.CanvasSizeText),
            new InspectorRow(UiLanguage.Resource("FrameRateLabel"), model.FrameRateText)
        ]);
        Section("Folder", UiLanguage.Resource("InspectorAssets"), WorkbenchIcon.Button("Import", "AddAsset", () => _ = RunAsync(ImportAsync)));
        var master = Document.Assets.FirstOrDefault(a => a.Id == Document.MasterId);
        var audio = Document.Assets.Count(a => a.Kind == AssetKind.Audio);
        var midi = Document.Assets.Count(a => a.Kind == AssetKind.Midi);
        properties.Children.AddRange([
            new InspectorRow(UiLanguage.Resource("Master"), master?.Name ?? UiLanguage.Resource("SequenceUnbound")),
            new InspectorRow(UiLanguage.Resource("InspectorAudioMidi"), $"{audio} / {midi}"),
            new InspectorRow(UiLanguage.Resource("InspectorVisualAssets"), Document.Assets.Count(a => a.Kind is AssetKind.Image or AssetKind.Video).ToString())
        ]);
        Section("Graph", UiLanguage.Resource("Panel.Graph"), WorkbenchIcon.Button("Fit", "FitAll", () =>
        {
            Window.ShowPanel(WorkbenchPanel.Graph);
            editor.Canvas.Fit();
        }));
        properties.Children.AddRange([
            new InspectorRow(UiLanguage.Resource("InspectorGraphStats"), $"{GraphData.Nodes.Length} / {GraphData.Connections.Length}"),
            new InspectorRow(UiLanguage.Resource("InspectorScripts"), Document.Scripts.Length.ToString())
        ]);
        Section("Timeline", UiLanguage.Resource("Panel.Timeline"));
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("InspectorTimeline"), Document.TimelineName));
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("InspectorTrackStats"),
            $"{Document.Sequence.Tracks.Length} / {Document.Sequence.Markers.Length}"));
        var issues = GraphCompiler.Validate(GraphData, false).Concat(AssetCatalog.BindingIssues(Document, true, NodeLabels.Title)).ToList();
        if (issues.Count > 0)
        {
            Section("Warning", UiLanguage.Resource("InspectorIssues"));
            foreach (var error in issues)
            {
                var message = Label(error, 12);
                message.Foreground = Brush.Parse("#EAB77D");
                properties.Children.Add(message);
            }
        }
    }

    private static UiLabel PortLabel(VisualNode node, NodePort port) =>
        NodeLabels.PortId(node, port) is { } id ? UiLanguage.Resource(id) : port.Name;

    private void Connections(VisualNode node)
    {
        Section("Link", UiLanguage.Resource("InspectorConnections"));
        var graph = GraphData;
        foreach (var port in node.Ports)
        {
            var ids = NodeInputs.Components(node, port).Select(c => c.Id).Append(port.Id).ToHashSet();
            var edges = graph.Connections.Where(edge => port.IsOutput
                ? edge.From == node.Id && ids.Contains(edge.Output)
                : edge.To == node.Id && ids.Contains(edge.Input));
            var neighbors = edges.Select(edge => graph.Nodes.FirstOrDefault(n =>
                n.Id == (port.IsOutput ? edge.To : edge.From))).ToArray();
            UiLabel type = port.Type switch
            {
                "Number" => UiLanguage.Resource("SequenceValue"),
                "Vector2" => UiLanguage.Resource("GraphTypeVector2"),
                "Audio" => UiLanguage.Resource("AssetAudio"),
                "Series" => UiLanguage.Resource("PortSeries"),
                "Notes" => UiLanguage.Resource("NodeNotes"),
                "Layer" => UiLanguage.Resource("SequenceLayer"),
                _ => port.Type
            };
            var value = InspectorRow.Description(neighbors.Length == 0 ? type : new UiLabel(() =>
                string.Join(UiLanguage.Get("InspectorConnectionSeparator"), neighbors.Select(neighbor =>
                    neighbor is null ? UiLanguage.Get("InspectorNodeRemoved") : NodeLabels.Title(neighbor)))));
            value.Foreground = GraphCanvas.Tint(port.Type);
            var label = PortLabel(node, port);
            var title = UiLanguage.Resource(port.IsOutput ? "InspectorOutput" : "InspectorInput", label);
            properties.Children.Add(new InspectorRow(title, value, new UiLabel(() => $"{label} · {type} · {port.Id}")));
        }
    }
}
