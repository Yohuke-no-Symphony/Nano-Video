using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InspectShaderAsset(GraphAsset graph, bool readOnly)
    {
        var outputs = graph.Graph.Nodes.Where(n => n.Kind is "ShaderVertex" or "ShaderPixel" or
            "ShaderCompute" or "ShaderComputeBuffer" or "GraphOutput").ToArray();
        AddCard(graph.Id, "ShaderStages", "Effect", UiLanguage.Resource("ShaderGraphStages"), graph.Name, () =>
        {
            foreach (var node in outputs)
            {
                var kind = node.Kind switch
                {
                    "ShaderVertex" => "ShaderStageVertex",
                    "ShaderPixel" => "ShaderStagePixel",
                    "ShaderCompute" or "ShaderComputeBuffer" => "ShaderStageCompute",
                    _ => "GraphOutput"
                };
                properties.Children.Add(new InspectorRow(UiLanguage.Resource(kind), ShaderNodeLink(graph, node)));
            }
            if (graph.Kind == GraphKind.Shader
                ? outputs.Count(n => n.Kind == "ShaderPixel") != 1 || outputs.Count(n => n.Kind == "ShaderVertex") > 1
                : outputs.Length == 0)
            {
                properties.Children.Add(InspectorRow.Description(graph.Kind == GraphKind.Shader
                    ? UiLanguage.Resource("ShaderGraphOutput") : UiLanguage.Resource("GraphSubgraphNeedsOutput", graph.Name)));
            }
        }).AddAction(WorkbenchIcon.Button("Open", "ProjectOpen", () => OpenGraphFile(graph.Id)));
        foreach (var input in GraphBlackboard.Inputs(graph.Graph))
        {
            ShaderNodeCard(graph, input, readOnly, asset: true);
        }
    }

    private void SelectShaderNode(GraphAsset graph, VisualNode node)
    {
        if (CurrentDefinition?.Id != graph.Id)
        {
            OpenGraphFile(graph.Id);
        }
        Window.ShowPanel(WorkbenchPanel.Graph);
        inspectedAssets = [];
        var same = selectedNode == node.Id;
        editor.SelectNode(node.Id);
        if (same)
        {
            InspectSelection();
        }
    }

    private Button ShaderNodeLink(GraphAsset graph, VisualNode node)
    {
        var link = Button(NodeLabels.TitleId(node) is { } key ? UiLanguage.Resource(key) : node.Label,
            () => SelectShaderNode(graph, node));
        link.Tag = node.Id;
        link.Name = "ShaderSelectNode";
        link.HorizontalAlignment = HorizontalAlignment.Stretch;
        return link;
    }

    private void InspectShaderNode(GraphAsset graph, VisualNode node)
    {
        var readOnly = IsPreset || assets.Model.Find(graph.Id) is { ReadOnly: true };
        ShaderNodeCard(graph, node, readOnly, asset: false);
        AddCard(node.Id, "ShaderConnections", "Link", UiLanguage.Resource("InspectorConnections"),
            node.Ports.Length.ToString(), () =>
            {
                foreach (var port in node.Ports)
                {
                    var names = NodeInputs.Components(node, port).Select(p => p.Id).Append(port.Id).ToHashSet();
                    var endpoints = graph.Graph.Connections.Where(edge => port.IsOutput
                        ? edge.From == node.Id && names.Contains(edge.Output)
                        : edge.To == node.Id && names.Contains(edge.Input));
                    var links = new StackPanel { Spacing = 3 };
                    foreach (var edge in endpoints)
                    {
                        var other = graph.Graph.Nodes.FirstOrDefault(n => n.Id == (port.IsOutput ? edge.To : edge.From));
                        links.Children.Add(other is null ? InspectorRow.Description(UiLanguage.Resource("InspectorNodeRemoved"))
                            : ShaderNodeLink(graph, other));
                    }
                    var label = UiLanguage.Resource(port.IsOutput ? "InspectorOutput" : "InspectorInput", PortLabel(node, port));
                    Control value = links.Children.Count > 0 ? links : InspectorRow.Description(port.Type);
                    properties.Children.Add(new InspectorRow(label, value, $"{port.Type} · {port.Id}"));
                }
            });
    }

    private void ShaderNodeCard(GraphAsset graph, VisualNode node, bool readOnly, bool asset)
    {
        var input = node.Kind == "GraphInput";
        var icon = node.Kind switch
        {
            "ShaderFunction" => "Code",
            "GraphInput" => "Properties",
            "ShaderTexture" or "ShaderTextureB" or "ShaderSample" => "SourceGrid",
            _ => "Effect"
        };
        var slot = input ? "ShaderInput" : "ShaderNode";
        UiLabel title = asset ? node.Label : UiLanguage.Resource(node.Kind == "BlackboardRead" ? "BlackboardRead" : NodeLabels.KindId(node.Kind));
        var card = AddCard(node.Id, slot, icon, title, input ? node.Ports.FirstOrDefault()?.Type ?? "" : node.Label,
            () => BuildShaderNode(graph, node, readOnly));
        if (asset)
        {
            card.AddAction(WorkbenchIcon.Button("Reveal", "InspectorLocate", () => SelectShaderNode(graph, node)));
        }
        else
        {
            card.AddAction(WorkbenchIcon.Button("Close", "ClearSelection", editor.ClearSelection));
        }
        if (readOnly)
        {
            card.LockFields();
        }
    }

    private void BuildShaderNode(GraphAsset graph, VisualNode node, bool readOnly)
    {
        if (node.Kind == "BlackboardRead")
        {
            var input = GraphBlackboard.Inputs(graph.Graph).FirstOrDefault(n => n.Id == node.BlackboardInputId);
            properties.Children.Add(input is null ? InspectorRow.Description(UiLanguage.Resource("GraphBlackboardMissingInput", node.Label))
                : ShaderNodeLink(graph, input));
            return;
        }

        var original = Document;
        var name = new NodeNameEditor(node.Label, NodeLabels.TitleId(node));
        name.Input.Name = "ShaderNodeName";
        void Update(VisualNode target, VisualNode changed, bool previewOnly)
        {
            // 固定检查器可能属于未打开的图，副本也可能共享节点 ID。只改创建此表单的图版本。
            if (readOnly || closing || Operations.IsEditingRestricted || !name.Input.IsAttachedToVisualTree() ||
                !name.Input.IsEffectivelyEnabled || !ReferenceEquals(Document, original) ||
                !original.Graphs.Any(item => ReferenceEquals(item, graph)))
            {
                return;
            }
            var next = ShaderNodeEdits.Replace(original, graph, target, changed);
            if (previewOnly)
            {
                TryRefreshFrame(next);
            }
            else if (next != original)
            {
                Edit(next);
            }
        }
        void Save(VisualNode value) => Update(node, value, false);
        void Preview(VisualNode value) => Update(node, value, true);
        SequenceText(UiLanguage.Resource("SequenceName"), name.Input.Text ?? "", _ =>
        {
            var label = name.Value.Trim();
            ArgumentException.ThrowIfNullOrWhiteSpace(label, UiLanguage.Get("GraphNodeName"));
            var ports = node.Kind is "GraphInput" or "GraphOutput"
                ? node.Ports.Select(port => port with { Name = label }).ToArray() : node.Ports;
            Save(node with { Label = label, Ports = ports });
        }, input: name.Input);

        switch (node.Kind)
        {
            case "GraphInput":
            case "GraphOutput":
                ShaderInterface(graph, node, Save, Preview);
                return;
            case "ShaderTexture" or "ShaderTextureB":
                properties.Children.Add(new InspectorRow(UiLanguage.Resource("ShaderFieldName"),
                    node.Kind == "ShaderTexture" ? "inputLayer" : "inputLayerB"));
                return;
            case "ShaderFunction":
                ShaderFunctionFields(node, Save);
                break;
            case "Subgraph":
                ShaderChildPicker(graph, node, Save);
                break;
            case "ShaderCompute" or "ShaderComputeBuffer":
                ShaderSetting(node, "Resource", Save, $"nv_state_{node.Id:N}");
                break;
            case "ShaderHistory" or "ShaderBufferHistory":
                var producer = node.Kind == "ShaderHistory" ? "ShaderCompute" : "ShaderComputeBuffer";
                var options = graph.Graph.Nodes.Where(n => n.Kind == producer).Select(ShaderGraphs.ResourceName);
                ShaderChoice(UiLanguage.Resource("ShaderFieldResource"), "ShaderHistorySource", options.Prepend(""),
                    node.Settings.GetValueOrDefault("Resource", ""), key => Save(ShaderNodeEdits.Setting(node, "Resource", key)));
                break;
            case "ShaderSample":
                var texture = ShaderTextureSource(graph, node);
                if (texture is not null)
                {
                    ShaderTexturePicker(graph, texture, replacement => Update(texture, replacement, false));
                }
                ShaderSampler(node, Save);
                break;
            case "Math":
                ShaderChoice(UiLanguage.Resource("NodeOperation"), "ShaderOperation", NodeInputs.Operations(node.Kind).Keys,
                    NodeInputs.Operation(node), key => Save(ShaderNodeEdits.Setting(node, "Operation", key)),
                    key => UiLanguage.Resource(NodeLabels.OperationId(node.Kind, key)));
                break;
        }
        ShaderPortFields(graph, node, Save, Preview);
    }
}
