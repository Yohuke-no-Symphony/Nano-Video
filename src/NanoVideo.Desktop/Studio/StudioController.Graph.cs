using System.Globalization;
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
using NanoVideo.Rendering;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly GraphEditorView editor = new();
    private readonly StackPanel properties = new() { Margin = new Thickness(12), Spacing = 6 };
    private Guid? selectedNode;

    private NodeGraph GraphData => Subgraphs.Refresh(CurrentDefinition?.Graph ?? new([], []), Document.Graphs);

    private void InitializeGraph()
    {
        assets.Model.GraphRequested += OpenGraphFile;
        assets.NewEffectRequested += kind => _ = RunAsync(() => CreateGraphAsync(false, kind));
        assets.CopyGraphRequested += id => _ = RunAsync(() => CopyGraphAsync(id));
        saved = Document;
        InitializeSubgraphs();
        Window.SetPanel(WorkbenchPanel.Graph, editor);
        Window.SetPanel(WorkbenchPanel.Properties, new ScrollViewer { Content = properties });
        editor.Edited += updated =>
        {
            var added = new List<ScriptAsset>();
            var nodes = updated.Nodes.Select(node =>
            {
                if (node.Kind is not ("Code" or "Draw") || node.ScriptId is not null ||
                    GraphData.Nodes.Any(old => old.Id == node.Id) ||
                    node.Source != NodeCatalog.Create(node.Kind, 0, 0).Source)
                {
                    return node;
                }
                var script = NewScript(node, Document.Scripts.Concat(added));
                added.Add(script);
                return node with { Label = script.Label, Source = script.Source };
            }).ToArray();
            ChangeGraph(updated with { Nodes = nodes });
        };
        editor.SelectionChanged += id =>
        {
            if (id.HasValue)
            {
                ClearSequenceSelection();
            }
            selectedNode = id;
            InspectSelection();
        };
        Changed += RefreshGraph;
        RefreshGraph();
    }

    private void RefreshGraph()
    {
        var switched = SwitchGraphContext();
        RefreshNavigation();
        editor.Canvas.Scripts = Document.Scripts;
        editor.SetGraph(GraphData);
        if (switched)
        {
            RestoreView();
        }
        InspectSelection();
    }

    private void ChangeGraph(NodeGraph graph)
    {
        Edit(ScriptAssets.Normalize(WithGraph(graph)));
    }

    private void ReplaceNode(VisualNode replacement) => ChangeGraph(WithNode(replacement));

    private NodeGraph WithNode(VisualNode replacement)
    {
        var nodes = GraphData.Nodes.Select(node => node.Id == replacement.Id ? replacement : node).ToArray();
        return GraphData with { Nodes = nodes };
    }

    private void InspectSelection()
    {
        properties.Children.Clear();
        if (ShowSequenceProperties())
        {
            return;
        }
        if (IsPreset)
        {
            Section("Graph", CurrentDefinition!.Name);
            properties.Children.Add(Button("复制到工程并编辑", () => _ = RunAsync(() => CopyGraphAsync(CurrentDefinition!.Id))));
            return;
        }
        var node = GraphData.Nodes.FirstOrDefault(item => item.Id == selectedNode);
        if (node is null)
        {
            ProjectOverview();
            return;
        }

        var name = new TextBox { Text = node.Label };
        var gain = new TextBox { Text = node.Gain.ToString(CultureInfo.CurrentCulture) };
        var color = InspectorRow.ColorValue($"#{node.Color:X8}");
        var title = node.Kind switch
        {
            "GraphInput" => "图输入",
            "GraphOutput" => "图输出",
            "Subgraph" => "子图实例",
            _ => NodeCatalog.Kinds.GetValueOrDefault(node.Kind, node.Kind)
        };
        Section("Properties", title,
            WorkbenchIcon.Button("Close", "取消选择", editor.ClearSelection));
        properties.Children.Add(new InspectorRow("名称", name));
        var interfaceType = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var initialValue = new TextBox();
        if (node.Kind is "GraphInput" or "GraphOutput")
        {
            interfaceType.ItemsSource = Subgraphs.Types;
            interfaceType.SelectedItem = node.Ports[0].Type;
            properties.Children.Add(new InspectorRow("端口类型", interfaceType));
            if (node.Kind == "GraphInput")
            {
                initialValue.Text = (node.Ports[0].DefaultValue ?? 0).ToString("R", CultureInfo.InvariantCulture);
                var row = new InspectorRow("默认数值", initialValue) { IsVisible = node.Ports[0].Type == "Number" };
                interfaceType.SelectionChanged += (_, _) => row.IsVisible = interfaceType.SelectedItem is "Number";
                properties.Children.Add(row);
            }
        }
        if (node.Kind == "Subgraph")
        {
            var file = Document.Graphs.FirstOrDefault(graph => graph.Id == node.GraphId);
            properties.Children.Add(new InspectorRow("子图文件", file is null ? "引用已丢失" : file.Name + ".nvgraph"));
            if (file is not null)
            {
                properties.Children.Add(Button("打开子图", () => EnterSubgraph(node.Id)));
            }
        }
        var kind = node.Kind switch
        {
            "Audio" => AssetKind.Audio,
            "Midi" => AssetKind.Midi,
            "Image" => AssetKind.Image,
            _ => (AssetKind?)null
        };
        var asset = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        if (node.Kind == "Marker")
        {
            asset.Items.Add(new ComboBoxItem { Content = "由特效实例绑定" });
            asset.SelectedIndex = 0;
            foreach (var marker in Document.Sequence.Markers.OrderBy(m => m.Start))
            {
                var choice = new ComboBoxItem { Content = marker.Name, Tag = marker.Id };
                asset.Items.Add(choice);
                if (marker.Id == node.AssetId)
                {
                    asset.SelectedItem = choice;
                }
            }
            properties.Children.Add(new InspectorRow("时间线标记", asset));
        }
        if (kind.HasValue)
        {
            asset.Items.Add(new ComboBoxItem { Content = "由特效实例绑定" });
            asset.SelectedIndex = 0;
            foreach (var item in Document.Assets.Where(a => SourceCompatibility.Accepts(kind.Value, a.Kind)))
            {
                var choice = new ComboBoxItem { Content = item.Name, Tag = item.Id };
                asset.Items.Add(choice);
                if (item.Id == node.AssetId)
                {
                    asset.SelectedItem = choice;
                }
            }
            properties.Children.Add(new InspectorRow("绑定素材", asset));
        }

        var effect = node.Kind is "Ring" or "MarchBars" or "Lanes" or "MirrorSpectrum" or "Stage";
        if (effect || node.Kind is "Map" or "Spectrum" or "DualSpectrum" or "Energy" or "Waveform" or "Code"
            or "Shader" or "Bars" or "Notes" or "Particles" or "Backdrop")
        {
            properties.Children.Add(new InspectorRow("增益", gain));
        }
        if (effect || node.Kind is "Shader" or "Bars" or "Notes" or "Particles" or "Backdrop")
        {
            properties.Children.Add(new InspectorRow("颜色 · ARGB", color));
        }
        var variable = new TextBox { Text = NodeInputs.Name(node) };
        if (NodeInputs.HasName(node.Kind))
        {
            properties.Children.Add(new InspectorRow(node.Kind is "LoopInput" or "For" ? "循环名" : "变量名", variable));
        }
        var backdrop = node.Kind == "Backdrop";
        var options = backdrop ? Backdrop.Modes : NodeInputs.Operations(node.Kind);
        var operation = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var secondary = InspectorRow.ColorValue(node.Settings.GetValueOrDefault("SecondaryColor", "#A88CFF"), allowAlpha: false);
        if (options.Count > 0)
        {
            var selected = backdrop ? node.Settings.GetValueOrDefault("Mode", "Aurora") : NodeInputs.Operation(node);
            foreach (var (key, label) in options)
            {
                var choice = new ComboBoxItem { Content = label, Tag = key };
                operation.Items.Add(choice);
                if (key == selected)
                {
                    operation.SelectedItem = choice;
                }
            }
            properties.Children.Add(new InspectorRow(backdrop ? "背景样式" : node.Kind == "Remap" ? "曲线" : "运算", operation));
        }
        if (backdrop)
        {
            properties.Children.Add(new InspectorRow("副色 · RGB", secondary));
        }
        var parameters = new Dictionary<string, (TextBox Input, string Label)>();
        void AddParameter(string id, string label, double initial)
        {
            var input = new TextBox
            {
                Text = node.Settings.GetValueOrDefault(id, initial.ToString("R", CultureInfo.InvariantCulture))
            };
            parameters.Add(id, (input, label));
            properties.Children.Add(new InspectorRow(label, input));
        }

        if (effect && node.Kind != "Stage")
        {
            AddParameter("AnchorX", "锚点 X", 0.5);
            AddParameter("AnchorY", "锚点 Y", 0.5);
            if (node.Kind is "MarchBars" or "Lanes")
            {
                AddParameter("Speed", "速度 · px/s", 300);
            }
            if (node.Kind == "MarchBars")
            {
                AddParameter("SwitchTime", "合奏起点 · 秒", 0);
            }
        }
        if (node.Kind is "Code" or "Draw" or "Shader")
        {
            if (Document.Scripts.FirstOrDefault(script => script.Id == node.ScriptId) is { } definition)
            {
                properties.Children.Add(new InspectorRow("脚本", definition.Label));
            }
            properties.Children.Add(Button("编辑代码", () => _ = RunAsync(() => OpenCodeAsync(node.Id))));
        }
        var ports = NodeInputs.Numbers(node).ToArray();
        var editors = new Dictionary<string, TextBox>();
        if (ports.Length > 0)
        {
            Section("Properties", "输入参数");
            var defaults = node.Kind is "Code" or "Draw"
                ? ScriptLanguage.Analyze(node.Source).Ports.Where(p => !p.IsOutput).DistinctBy(p => p.Id)
                    .ToDictionary(p => p.Id, p => p.DefaultValue.ToString("R", CultureInfo.InvariantCulture))
                : [];
            foreach (var port in ports)
            {
                var connected = GraphData.Connections.Any(edge => edge.To == node.Id && edge.Input == port.Id);
                var input = new TextBox
                {
                    Text = connected ? "连线控制" : NodeInputs.Text(node, port.Id),
                    PlaceholderText = NodeInputs.UsesClock(node, port.Id) ? "动画时间（秒）" :
                        defaults.GetValueOrDefault(port.Id, port.Id is "pivotX" or "pivotY" ? "画布中心" : "默认"),
                    IsEnabled = !connected
                };
                editors[port.Id] = input;
                properties.Children.Add(new InspectorRow(port.Name, input));
            }
        }
        VisualNode ReadProperties()
        {
            var scale = ReadNumericProperty(gain.Text, "增益", true);
            var settings = new Dictionary<string, string>(node.Settings);
            foreach (var (id, parameter) in parameters)
            {
                var value = ReadNumericProperty(parameter.Input.Text, parameter.Label, effect);
                if (effect)
                {
                    ValidateEffectParameter(id, value);
                }
                settings[id] = value.ToString("R", CultureInfo.InvariantCulture);
            }
            if (NodeInputs.HasName(node.Kind))
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(variable.Text, "名称");
                settings["Name"] = variable.Text.Trim();
            }
            if (options.Count > 0)
            {
                settings[backdrop ? "Mode" : "Operation"] = (operation.SelectedItem as ComboBoxItem)?.Tag as string
                    ?? throw new InvalidDataException("请选择有效的选项。");
            }
            if (backdrop)
            {
                settings["SecondaryColor"] = $"#{Color.Parse(secondary.Text!).ToUInt32() & 0xFFFFFF:X6}";
            }
            var updated = node with { Settings = settings };
            foreach (var (id, input) in editors.Where(pair => pair.Value.IsEnabled))
            {
                if (input.Text != NodeInputs.Text(node, id))
                {
                    updated = NodeInputs.WithValue(updated, id, input.Text ?? "");
                }
            }
            ArgumentException.ThrowIfNullOrWhiteSpace(name.Text, "节点名称");
            if (node.Kind is "GraphInput" or "GraphOutput")
            {
                var type = (string)interfaceType.SelectedItem!;
                var value = node.Kind == "GraphInput" && type == "Number"
                    ? ReadNumericProperty(initialValue.Text, "默认数值", false) : 0;
                updated = updated with
                {
                    Ports = Subgraphs.Port(node.Kind == "GraphInput", name.Text, type, node.X, node.Y, value).Ports
                };
            }
            return updated with
            {
                Label = name.Text!, Gain = scale, Color = Color.Parse(color.Text!).ToUInt32(),
                AssetId = kind.HasValue || node.Kind == "Marker" ? (asset.SelectedItem as ComboBoxItem)?.Tag as Guid? : node.AssetId
            };
        }

        properties.Children.Add(Button("应用属性", () => _ = RunAsync(() =>
        {
            ReplaceNode(ReadProperties());
            return Task.CompletedTask;
        }), true));

        if (kind == AssetKind.Midi)
        {
            AddGroupActions(asset.Items.Count > 1, ReadProperties);
        }

        Connections(node);
    }

    private static double ReadNumericProperty(string? text, string label, bool singlePrecision)
    {
        if ((!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var number) &&
             !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) ||
            !double.IsFinite(number) || singlePrecision && !float.IsFinite((float)number))
        {
            throw new ArgumentException($"{label}需要有效数值。");
        }
        return number;
    }

    private static void ValidateEffectParameter(string id, double value)
    {
        switch (id)
        {
            case "AnchorX" or "AnchorY" when value is < 0 or > 1:
                throw new ArgumentException("锚点坐标需位于 0 与 1 之间。");
            case "Speed" when (float)value <= 0:
                throw new ArgumentException("移动速度必须大于 0。");
            case "SwitchTime" when value < 0:
                throw new ArgumentException("合奏起点不能为负数。");
        }
    }
}
