using Avalonia.Controls;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Vfx;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InspectVfxAsset(GraphAsset graph, bool readOnly)
    {
        var inputs = GraphBlackboard.Inputs(graph.Graph).ToArray();
        var summary = AddCard(graph.Id, "VfxAsset", "Effect", UiLanguage.Resource("ComponentVisualEffect"),
            graph.Category, () =>
            {
                properties.Children.Add(new InspectorRow(UiLanguage.Resource("InspectorVfxSimulation"),
                    $"{VfxSimulation.STEPS_PER_SECOND} Hz"));
                var outputs = graph.Graph.Nodes.Where(node => node.Kind == "GraphOutput")
                    .Select(NodeLabels.Title).ToArray();
                properties.Children.Add(new InspectorRow(UiLanguage.Resource("InspectorVfxOutput"),
                    outputs.Length == 0 ? UiLanguage.Get("Missing") :
                    string.Join(UiLanguage.Get("InspectorConnectionSeparator"), outputs)));
                foreach (var input in inputs)
                {
                    VfxPublicInput(graph, input, readOnly);
                }
            });
        if (readOnly)
        {
            summary.LockFields();
        }
        var sources = graph.Graph.Nodes.Where(node => node.Kind is "Image" or "Midi" or "LoadMaterial")
            .Where(node => !IsInlineSource(graph.Graph, node)).ToArray();
        if (sources.Length > 0)
        {
            var card = AddCard(graph.Id, "VfxSources", "Link", UiLanguage.Resource("InspectorVfxSource"), "", () =>
            {
                foreach (var source in sources)
                {
                    VfxSourcePicker(graph, source, new UiLabel(() => NodeLabels.Title(source)), source.Kind, readOnly);
                }
            });
            if (readOnly)
            {
                card.LockFields();
            }
        }
        foreach (var node in graph.Graph.Nodes.Where(IsVfxStage).OrderBy(VfxStage))
        {
            VfxCard(graph, node, false, readOnly);
        }
    }

    private static bool IsVfxStage(VisualNode node) => node.Kind.StartsWith("Vfx", StringComparison.Ordinal) &&
        VfxNodes.IsSupported(node.Kind);

    private static int VfxStage(VisualNode node) => node.Kind switch
    {
        "VfxPoint" or "VfxRectangle" or "VfxCircle" or "VfxImageMask" or "VfxTextOutline" => 0,
        "VfxBeat" or "VfxMarker" or "VfxNote" or "VfxEmit" or "VfxInitialize" => 1,
        "VfxParticle" or "VfxField" or "VfxMotion" or "VfxCollision" => 2,
        _ => 3
    };

    private bool InspectVfxNode(GraphAsset graph, VisualNode node)
    {
        if (!IsVfxStage(node) && node.Kind is not ("Image" or "Midi" or "LoadMaterial") &&
            !(node.Kind == "GraphInput" && GraphInputDefaults.IsDeclaration(node) && node.Ports.Length == 1))
        {
            // Variables, subgraphs and system ports keep their graph-wide compatibility checks.
            return false;
        }
        VfxCard(graph, node, true, IsPreset);
        return true;
    }

    private void VfxCard(GraphAsset graph, VisualNode node, bool selected, bool readOnly)
    {
        var (icon, category) = VfxStage(node) switch
        {
            0 => ("Region", "GraphVfxSource"),
            1 => ("Effect", "GraphVfxSpawn"),
            2 => ("ClipTransform", "GraphVfxSimulate"),
            _ => ("SourceGrid", "GraphVfxOutput")
        };
        if (!IsVfxStage(node))
        {
            category = "InspectorVfxSource";
        }
        var title = new UiLabel(() => NodeLabels.Title(node));
        var card = AddCard(node.Id, node.Kind, icon, title, UiLanguage.Get(category), () =>
        {
            if (selected)
            {
                var name = new NodeNameEditor(node.Label, NodeLabels.TitleId(node));
                name.Input.Name = "Vfx_name";
                SequenceText(UiLanguage.Resource("SequenceName"), name.Input.Text ?? "", _ =>
                {
                    var label = name.Value.Trim();
                    ArgumentException.ThrowIfNullOrWhiteSpace(label, UiLanguage.Get("GraphNodeName"));
                    UpdateVfxNode(graph, node with { Label = label });
                }, input: name.Input);
            }
            if (node.Kind == "GraphInput")
            {
                VfxInputType(graph, node);
                VfxPublicInput(graph, node, readOnly);
            }
            if (node.Kind is "Image" or "Midi" or "LoadMaterial")
            {
                VfxSourcePicker(graph, node, UiLanguage.Resource(node.Kind == "LoadMaterial" ? "ProjectMaterial" :
                    "GraphBoundAsset"), node.Kind, readOnly);
            }
            if (node.Kind == "VfxMarker")
            {
                VfxMarkerPicker(graph, node);
            }
            foreach (var port in node.Ports.Where(item => !item.IsOutput && item.Widget != "hide"))
            {
                VfxPort(graph, node, port, readOnly);
            }
            if (selected || node.Kind == "VfxParticle")
            {
                foreach (var port in node.Ports.Where(item => item.IsOutput))
                {
                    var destinations = graph.Graph.Connections.Where(edge => edge.From == node.Id &&
                        (edge.Output == port.Id || NodeInputs.Components(node, port).Any(axis => axis.Id == edge.Output)))
                        .Select(edge => graph.Graph.Nodes.FirstOrDefault(item => item.Id == edge.To)).OfType<VisualNode>()
                        .DistinctBy(item => item.Id).ToArray();
                    properties.Children.Add(new InspectorRow(UiLanguage.Resource("InspectorOutput", PortLabel(node, port)),
                        new UiLabel(() => destinations.Length > 0
                            ? string.Join(UiLanguage.Get("InspectorConnectionSeparator"), destinations.Select(NodeLabels.Title))
                            : UiLanguage.Get("SequenceUnbound"))));
                }
            }
        });
        var navigation = selected
            ? WorkbenchIcon.Button("Close", "ClearSelection", editor.ClearSelection)
            : WorkbenchIcon.Button("Open", "OpenGraph", () => FocusVfxNode(graph, node));
        navigation.Name = selected ? "VfxCloseNode" : "VfxOpenNode";
        card.AddAction(navigation);
        if (readOnly)
        {
            // The preset canvas is disabled. Its header only navigates between the asset and a stage.
            card.LockFields(allowNavigation: true);
        }
    }

    private void FocusVfxNode(GraphAsset graph, VisualNode node)
    {
        if (Definition(graph.Id)?.Graph.Nodes.Any(item => item.Id == node.Id) != true)
        {
            return;
        }
        collapsedCards.Remove((node.Id, node.Kind));
        inspectedAssets = [];
        OpenGraphFile(graph.Id);
        editor.SelectNode(node.Id);
    }

    private void UpdateVfxNode(GraphAsset owner, VisualNode next)
    {
        var graph = owner.Graph;
        if (graph.Nodes.FirstOrDefault(node => node.Id == next.Id) is not { } current || current == next)
        {
            return;
        }
        if (next.Kind == "GraphInput")
        {
            ValidateInputChange(graph, next);
        }
        UpdateVfxGraph(owner, graph with { Nodes = graph.Nodes.Select(node => node.Id == next.Id ? next : node).ToArray() });
    }

    private void UpdateVfxGraph(GraphAsset owner, NodeGraph next)
    {
        // Asset inspection, including a detached pin, is independent of the graph shown on the canvas.
        if (closing || Operations.IsEditingRestricted || !Document.Graphs.Contains(owner))
        {
            throw ReferenceChanged();
        }
        var updated = GraphEdits.Replace(Document, owner.Id, next);
        if (dragDocument is not null)
        {
            if (ReferenceEquals(Document, dragDocument))
            {
                TryRefreshFrame(updated);
            }
            return;
        }
        Edit(ScriptAssets.Normalize(updated));
    }
}
