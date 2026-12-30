using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void VfxConnection(GraphAsset graph, Connection wire, UiLabel title)
    {
        var source = graph.Graph.Nodes.FirstOrDefault(item => item.Id == wire.From);
        if (source is null)
        {
            properties.Children.Add(new InspectorRow(title, UiLanguage.Resource("InspectorNodeRemoved")));
            return;
        }
        var label = InspectorRow.Description(new UiLabel(() => NodeLabels.Title(source)));
        var locate = WorkbenchIcon.Button("Open", "OpenGraph", () => FocusVfxNode(graph, source));
        Grid.SetColumn(locate, 1);
        var value = new Grid
        {
            Name = "VfxConnected_" + wire.Input.Replace('.', '_'), Tag = source.Id,
            ColumnDefinitions = new("*,Auto"), Children = { label, locate }
        };
        properties.Children.Add(new InspectorRow(title, value, UiLanguage.Resource("GraphConnected")));
    }

    private void VfxMarkerPicker(GraphAsset graph, VisualNode node)
    {
        var markers = Document.Sequence.Markers.OrderBy(marker => marker.Start).ToArray();
        var index = Array.FindIndex(markers, marker => marker.Id == node.AssetId);
        var initial = node.AssetId is null ? 0 : index >= 0 ? index + 1 : -1;
        var picker = new ComboBox
        {
            Name = "Vfx_marker", HorizontalAlignment = HorizontalAlignment.Stretch,
            ItemsSource = markers.Select(marker => marker.Name).Prepend(UiLanguage.Get("GraphInstanceBinding")).ToArray(),
            SelectedIndex = initial, PlaceholderText = UiLanguage.Get("Missing")
        };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedIndex >= 0 && picker.SelectedIndex != initial)
            {
                var id = picker.SelectedIndex == 0 ? (Guid?)null : markers[picker.SelectedIndex - 1].Id;
                _ = RunAsync(() =>
                {
                    UpdateVfxNode(graph, node with { AssetId = id });
                    return Task.CompletedTask;
                });
            }
        };
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("GraphTimelineMarker"), picker));
    }

    private static bool IsInlineSource(NodeGraph graph, VisualNode source) =>
        graph.Connections.Where(edge => edge.From == source.Id).Take(2).ToArray() is [var wire] &&
        graph.Nodes.Any(target => target.Id == wire.To && IsVfxStage(target));

    private bool VfxSlot(GraphAsset graph, VisualNode node, NodePort port, Connection? wire, bool readOnly)
    {
        var type = port.Type switch
        {
            "Material" => "LoadMaterial",
            "Notes" => "Midi",
            _ => "Image"
        };
        var title = PortLabel(node, port);
        if (wire is not null)
        {
            // Never rewrite a shared, computed or public source as a side effect of changing one slot.
            var source = graph.Graph.Nodes.FirstOrDefault(item => item.Id == wire.From);
            if (source is null || source.Kind != type || !IsInlineSource(graph.Graph, source))
            {
                return false;
            }
            VfxSourcePicker(graph, source, title, port.Id, readOnly, port.Type == "Notes" ? null : wire);
            return true;
        }

        var output = type == "LoadMaterial" ? "Material" : type;
        var target = new AssetReferenceField(node.Id, port.Id, [output], null, true) { Locked = readOnly };
        var fallback = node.Kind is "VfxImageMask" or "VfxTextOutline" ? "ClipPrimaryContent" : "SequenceUnbound";
        properties.Children.Add(new InspectorRow(title, ReferencePicker(target, VfxChoices(output, fallback),
            null, "Vfx_" + port.Id, id =>
            {
                if (id is not { } selected)
                {
                    return;
                }
                var source = NewVfxSource(graph.Graph, node, type);
                if (type == "LoadMaterial")
                {
                    var resource = Document.Resources.Single(item => item.Id == selected);
                    using var program = LoadMaterial(Document, ReadMaterial(resource));
                    source = source with { MaterialId = selected };
                }
                else
                {
                    source = source with { AssetId = selected };
                }
                ConnectVfxSource(graph, node, port, source);
            })));
        return true;
    }

    private void VfxSourcePicker(GraphAsset graph, VisualNode source, UiLabel title, string name, bool readOnly,
        Connection? slot = null)
    {
        var type = source.Kind switch
        {
            "LoadMaterial" => "Material",
            "Midi" => "Midi",
            "GraphInput" when source.Ports is [{ Type: "Notes" }] => "Midi",
            _ => "Image"
        };
        var field = type == "Material" ? nameof(VisualNode.MaterialId) : nameof(VisualNode.AssetId);
        var current = type == "Material" ? source.MaterialId : source.AssetId;
        var clear = type != "Material" || slot is not null;
        var target = new AssetReferenceField(source.Id, field, [type], current, clear) { Locked = readOnly };
        var options = VfxChoices(type, slot is not null ? "SequenceUnbound" : "GraphInstanceBinding");
        if (!clear)
        {
            options = options[1..];
        }
        properties.Children.Add(new InspectorRow(title, ReferencePicker(target, options, current, "Vfx_" + name, id =>
        {
            if (id is null && slot is not null)
            {
                // Clearing an optional slot removes its wire. An empty LoadMaterial node in a live
                // branch would fail evaluation, and a connected mask would suppress the host's content.
                UpdateVfxGraph(graph, GraphEdits.Disconnect(graph.Graph, slot));
                return;
            }
            var next = SetReference(Document, source.Id, field, id, graphId: graph.Id);
            if (next != Document)
            {
                UpdateVfxGraph(graph, next.Graphs.Single(item => item.Id == graph.Id).Graph);
            }
        })));
    }

    private (Guid? Id, string Name)[] VfxChoices(string type, string empty)
    {
        // Particle masks and sprite textures are sampled from the pipeline's static image table.
        var options = type == "Material"
            ? Document.Resources.Where(item => item.Extension == ".nvmat" && !item.Missing)
                .Select(item => ((Guid?)item.Id, item.Name))
            : Document.Assets.Where(item => item.Kind == (type == "Midi" ? AssetKind.Midi : AssetKind.Image))
                .Select(item => ((Guid?)item.Id, item.Name));
        return [(null, UiLanguage.Get(empty)), .. options];
    }

    private static VisualNode NewVfxSource(NodeGraph graph, VisualNode target, string kind)
    {
        var source = NodeCatalog.Create(kind, target.X - NodeCard.WIDTH - 64, target.Y);
        var slot = new GraphScene(new([source], [])).Bounds;
        foreach (var obstacle in new GraphScene(graph).Cards.OrderBy(card => card.Bounds.Top))
        {
            if (obstacle.Bounds.Inflate(12).Intersects(slot))
            {
                slot = slot.Translate(new(0, obstacle.Bounds.Bottom + 24 - slot.Top));
            }
        }
        return source with { Y = slot.Top };
    }

    private void ConnectVfxSource(GraphAsset graph, VisualNode target, NodePort port, VisualNode source)
    {
        var output = source.Ports.Single(item => item.IsOutput && item.Type == port.Type);
        var next = graph.Graph with { Nodes = [.. graph.Graph.Nodes, source] };
        var wired = GraphEdits.Connect(next, new(source.Id, output.Id, target.Id, port.Id), null);
        UpdateVfxGraph(graph, wired);
    }
}
