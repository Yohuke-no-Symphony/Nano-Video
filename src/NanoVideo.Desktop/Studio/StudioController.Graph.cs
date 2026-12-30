using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.NodeEditor;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Rendering;
using NanoVideo.Rendering.Effects;
using NanoVideo.Scripting;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly GraphEditorView editor = new();
    private readonly StackPanel mainProperties = new() { Margin = new Thickness(12), Spacing = 6 };
    private StackPanel properties => cardFields ?? buildingInspector?.Fields ?? mainProperties;
    private Guid? selectedNode;
    private Guid? committingNodeField;

    private NodeGraph GraphData => Subgraphs.Refresh(CurrentDefinition?.Graph ?? new([], []), Document.Graphs);

    private void InitializeGraph()
    {
        assets.Model.GraphRequested += OpenGraphFile;
        assets.NewEffectRequested += kind => _ = RunAsync(() => CreateGraphAsync(false, kind));
        assets.CopyGraphRequested += id => _ = RunAsync(() => CopyGraphAsync(id));
        saved = Document;
        InitializeSubgraphs();
        InitializeBlackboard();
        Window.SetPanel(WorkbenchPanel.Graph, editor);
        Window.SetPanel(WorkbenchPanel.Properties, InspectorScroll(mainProperties, null));
        editor.NumberFallback = NumberFallback;
        editor.NumberDragStarted += BeginNumberDrag;
        editor.PreviewRequested += PreviewGraph;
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
            if (dragDocument is not null)
            {
                FinishNumberDrag(() => ChangeGraph(updated with { Nodes = nodes }));
            }
            else
            {
                ChangeGraph(updated with { Nodes = nodes });
            }
        };
        editor.SelectionChanged += id =>
        {
            selectedNode = id;
            if (id.HasValue)
            {
                inspectedAssets = [];
            }
            else if (inspectedAssets.Length != 0 || SequenceEditor.Selection == default && InspectOpenGraph())
            {
                return;
            }
            InspectSelection();
            if (id.HasValue)
            {
                Window.Workbench.SelectInspector(WorkbenchPanel.Properties);
            }
        };
        // SequenceEditor.Show refreshes the inspector once the new timeline data is bound.
        Changed += () => RefreshGraph(false);
        UiLanguage.Changed += RefreshGraphLanguage;
        Window.Closed += (_, _) => UiLanguage.Changed -= RefreshGraphLanguage;
        RefreshGraph();
    }

    private void RefreshGraphLanguage()
    {
        if (IsPreset)
        {
            editor.SetGraph(GraphPresets.Localize(CurrentDefinition!).Graph);
        }
        else if (selectedNode is null && SequenceEditor.Selection == default)
        {
            InspectSelection();
        }
    }

    private void RefreshGraph(bool inspect = true)
    {
        var switched = SwitchGraphContext();
        RefreshNavigation();
        editor.Canvas.Scripts = Document.Scripts;
        editor.SetGraph(IsPreset ? GraphPresets.Localize(CurrentDefinition!).Graph : GraphData);
        if (switched)
        {
            RestoreView();
        }
        if (inspect)
        {
            InspectSelection();
        }
    }

    private void ChangeGraph(NodeGraph graph)
    {
        Edit(ScriptAssets.Normalize(WithGraph(graph)));
    }

    private void ReplaceNode(VisualNode replacement) => ChangeGraph(WithNode(replacement));

    private NodeGraph WithNode(VisualNode replacement)
    {
        var graph = GraphData;
        if (replacement.Kind == "GraphInput")
        {
            if (graph.Nodes.FirstOrDefault(n => n.Id == replacement.Id)?.Ports.FirstOrDefault()?.Type !=
                replacement.Ports.FirstOrDefault()?.Type)
            {
                replacement = replacement with { AssetId = null };
            }
            ValidateInputChange(graph, replacement);
        }
        var nodes = graph.Nodes.Select(node => node.Id == replacement.Id ? replacement : node).ToArray();
        return GraphBlackboard.Refresh(graph with { Nodes = nodes });
    }

    private string[] MaterialProperties(VisualNode node)
    {
        var graph = GraphData;
        var start = node.Id;
        HashSet<Guid> visited = [];
        while (visited.Add(start) &&
            graph.Connections.FirstOrDefault(c => c.To == start && c.Input == "material") is { } edge &&
            graph.Nodes.FirstOrDefault(n => n.Id == edge.From) is { } source)
        {
            start = source.Id;
            if (source.Kind != "LoadMaterial" || Document.Resources.FirstOrDefault(r =>
                r.Id == source.MaterialId && !r.Missing && r.Extension == ".nvmat") is not { } item)
            {
                continue;
            }
            try
            {
                using var program = LoadMaterial(ReadMaterial(item));
                var width = node.Kind == "SetMaterialFloat" ? 1 : 2;
                return program.Properties.Where(p => p.IsNumeric && p.Widget != "hide" && p.AcceptsValue(width))
                    .Select(p => p.Name).ToArray();
            }
            catch (Exception error) when (error is InvalidOperationException or ArgumentException or InvalidDataException or System.Text.Json.JsonException)
            {
                properties.Children.Add(InspectorRow.Description(error.Message));
                break;
            }
        }
        return [];
    }

    private InspectorHeader NodeHeader(GraphAsset graph, VisualNode node)
    {
        var header = new InspectorHeader(AssetIcons.Graph(graph.Kind), graph.Name, graph.Path, asset: true);
        if (node.Kind == "Subgraph" && Document.Graphs.Any(child => child.Id == node.GraphId))
        {
            header.AddMenu("Open", "OpenGraph", () => EnterSubgraph(node.Id));
        }
        if (node.Kind is "Code" or "Draw" or "Shader")
        {
            header.AddMenu("Code", "Editor", () => _ = RunAsync(() => OpenCodeAsync(node.Id)));
        }
        else if (node.Kind == "ShaderFunction" && node.ScriptId is { } linked &&
            Document.Scripts.Any(script => script.Id == linked && script.Kind == "Shader" && !script.Missing))
        {
            header.AddMenu("Code", "Editor", () => _ = RunAsync(() => OpenCodeAsync(linked)));
        }
        if (graph.Kind == GraphKind.Shader && node.Kind is "ShaderTexture" or "ShaderTextureB" &&
            assets.Model.Find(graph.Id) is not { ReadOnly: true })
        {
            header.AddMenu("SourceGrid", "ShaderExposeTexture", () => _ = RunAsync(() =>
            {
                if (!closing && !Operations.IsEditingRestricted && selectedNode == node.Id &&
                    ReferenceEquals(CurrentDefinition, graph))
                {
                    Edit(ShaderNodeEdits.Replace(Document, graph, node, ShaderNodeEdits.ExposeTexture(graph, node)));
                }
                return Task.CompletedTask;
            }));
        }
        return header;
    }

    private void InspectPrimaryProperties()
    {
        if (committingNodeField.HasValue && selectedNode == committingNodeField)
        {
            // Commit only the dragged field and retain other pending form edits.
            return;
        }
        properties.Children.Clear();
        if (selectedNode is null && ShowSequenceProperties())
        {
            return;
        }
        if (CurrentDefinition is { } preset && GraphPresets.NameId(preset) is { } presetId)
        {
            var header = new InspectorHeader(AssetIcons.Graph(preset.Kind), UiLanguage.Get(presetId), preset.Path, asset: true);
            AddGraphCopyAction(header, preset.Id);
            properties.Children.Add(header);
            if (preset.Kind == GraphKind.Vfx && GraphData.Nodes.FirstOrDefault(item => item.Id == selectedNode) is { } selected)
            {
                InspectVfxNode(preset, selected);
            }
            return;
        }
        var node = GraphData.Nodes.FirstOrDefault(item => item.Id == selectedNode);
        if (node is null)
        {
            ProjectOverview();
            return;
        }
        if (CurrentDefinition is { } selectedGraph)
        {
            properties.Children.Add(NodeHeader(selectedGraph, node));
        }

        if (CurrentDefinition is { } shaderGraph && GraphModes.IsShader(shaderGraph.Kind))
        {
            InspectShaderNode(shaderGraph, node);
            return;
        }
        if (CurrentDefinition is { Kind: GraphKind.Vfx } vfxGraph && InspectVfxNode(vfxGraph, node))
        {
            return;
        }

        if (node.Kind == "BlackboardRead")
        {
            Section("Properties", UiLanguage.Resource("BlackboardRead"),
                WorkbenchIcon.Button("Close", "ClearSelection", editor.ClearSelection));
            if (GraphBlackboard.Inputs(GraphData).FirstOrDefault(input => input.Id == node.BlackboardInputId) is { } input)
            {
                properties.Children.Add(Button(input.Label, () => editor.SelectNode(input.Id)));
            }
            Connections(node);
            return;
        }

        void Drag(NumericDragLabel label, Func<VisualNode, double, VisualNode> change)
        {
            label.Culture = CultureInfo.InvariantCulture;
            label.Started = BeginNumberDrag;
            label.Preview = value => PreviewGraph(WithNode(change(node, value)));
            label.Canceled = () => FinishNumberDrag(null);
            label.Completed = value => FinishNumberDrag(() =>
            {
                committingNodeField = node.Id;
                try
                {
                    var updated = change(node, value);
                    ReplaceNode(updated);
                    node = updated;
                }
                finally
                {
                    committingNodeField = null;
                }
            });
        }

        var name = new NodeNameEditor(node.Label, NodeLabels.TitleId(node));
        var gain = new TextBox { Text = node.Gain.ToString(CultureInfo.CurrentCulture) };
        var color = InspectorRow.ColorValue($"#{node.Color:X8}");
        var title = UiLanguage.Resource(NodeLabels.KindId(node.Kind));
        Section("Properties", title,
            WorkbenchIcon.Button("Close", "ClearSelection", editor.ClearSelection));
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("SequenceName"), name.Input));
        var interfaceType = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var initialValue = new TextBox();
        var defaultVector = node.Ports.FirstOrDefault()?.VectorDefaultValue ?? default;
        var initialX = new TextBox { Text = defaultVector.X.ToString("R", CultureInfo.InvariantCulture) };
        var initialY = new TextBox { Text = defaultVector.Y.ToString("R", CultureInfo.InvariantCulture) };
        if (node.Kind is "SetVariable" or "GetVariable")
        {
            interfaceType.ItemsSource = editor.InputTypes.Where(LogicGraphs.Types.Contains).ToArray();
            interfaceType.SelectedItem = node.Ports[0].Type;
            properties.Children.Add(new InspectorRow(UiLanguage.Resource("GraphPortType"), interfaceType));
        }
        if (node.Kind is "GraphInput" or "GraphOutput")
        {
            interfaceType.ItemsSource = node.Kind == "GraphInput" ? editor.InputTypes : GraphModes.OutputTypes(editor.Canvas.Mode);
            interfaceType.IsEnabled = !node.Settings.ContainsKey("Role");
            interfaceType.SelectedItem = node.Ports[0].Type;
            properties.Children.Add(new InspectorRow(UiLanguage.Resource("GraphPortType"), interfaceType));
            if (node.Kind == "GraphInput")
            {
                initialValue.Text = (node.Ports[0].DefaultValue ?? 0).ToString("R", CultureInfo.InvariantCulture);
                var label = UiLanguage.Resource("GraphDefaultNumber");
                var drag = new NumericDragLabel(initialValue, .01);
                var defaults = new VectorEditor(initialX, initialY, .01);
                var row = new InspectorRow(label, initialValue, drag: drag);
                var pair = new InspectorRow(label, defaults);
                Drag(drag, (n, v) => n with { Ports = [n.Ports[0] with { DefaultValue = v }] });
                void Component(NumericDragLabel axis, int index) => Drag(axis, (n, v) =>
                {
                    var port = n.Ports[0];
                    var value = (port.VectorDefaultValue ?? default).WithComponent(index, v);
                    return n with { Ports = [port with { VectorDefaultValue = value }] };
                });
                Component(defaults.XLabel, 0);
                Component(defaults.YLabel, 1);
                void RefreshType()
                {
                    row.IsVisible = interfaceType.SelectedItem is "Number";
                    pair.IsVisible = interfaceType.SelectedItem is "Vector2";
                    drag.IsEnabled = defaults.XLabel.IsEnabled = defaults.YLabel.IsEnabled =
                        Equals(interfaceType.SelectedItem, node.Ports[0].Type);
                }
                RefreshType();
                interfaceType.SelectionChanged += (_, _) => RefreshType();
                properties.Children.Add(row);
                properties.Children.Add(pair);
            }
        }
        var draftReference = node;
        Control DraftPicker(ComboBox picker, string field)
        {
            if (CurrentDefinition is not { } graph || IsPreset)
            {
                return picker;
            }
            var reference = NodeReference(Document, graph, node, field).Field;
            var options = picker.Items.OfType<ComboBoxItem>().Select(option => option.Tag as Guid?).ToArray();
            return ReferencePicker(reference, picker, options, value =>
            {
                var next = SetReference(Document, node.Id, field, value, graphId: graph.Id);
                draftReference = next.Graphs.Single(g => g.Id == graph.Id).Graph.Nodes.Single(n => n.Id == node.Id);
            }, draft: true);
        }
        ComboBox References(string name, IEnumerable<(Guid Id, string Name)> items, Guid? current)
        {
            var picker = new ComboBox { Name = name, HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var item in items)
            {
                var option = new ComboBoxItem { Content = item.Name, Tag = item.Id };
                picker.Items.Add(option);
                if (item.Id == current)
                {
                    picker.SelectedItem = option;
                }
            }
            return picker;
        }
        if (node.Kind == "Subgraph")
        {
            var children = editor.Canvas.Graphs;
            var subgraph = References("InspectorSubgraph", children.Select(g => (g.Id, g.Name)), node.GraphId);
            properties.Children.Add(new InspectorRow(UiLanguage.Resource("GraphSubgraphFile"),
                DraftPicker(subgraph, nameof(VisualNode.GraphId))));
        }
        ComboBox? material = null;
        AutoCompleteBox? parameterName = null;
        if (node.Kind == "LoadMaterial")
        {
            material = new ComboBox { Name = "GraphMaterial", HorizontalAlignment = HorizontalAlignment.Stretch };
            material.Items.Add(Choice("SequenceUnbound"));
            material.SelectedIndex = 0;
            foreach (var item in Document.Resources.Where(r => !r.Missing && r.Extension == ".nvmat"))
            {
                var option = new ComboBoxItem { Content = item.Path, Tag = item.Id };
                material.Items.Add(option);
                if (item.Id == node.MaterialId)
                {
                    material.SelectedItem = option;
                }
            }
            if (node.MaterialId is { } missingId && material.SelectedIndex == 0)
            {
                var missing = new ComboBoxItem { Content = UiLanguage.Get("GraphMissingReference") + " · " + missingId, Tag = missingId };
                material.Items.Add(missing);
                material.SelectedItem = missing;
            }
            properties.Children.Add(new InspectorRow(UiLanguage.Resource("ProjectMaterial"),
                DraftPicker(material, nameof(VisualNode.MaterialId))));
        }
        if (node.Kind is "SetMaterialFloat" or "SetMaterialVector")
        {
            var uniforms = MaterialProperties(node);
            parameterName = new AutoCompleteBox
            {
                Name = "GraphMaterialProperty", MinimumPrefixLength = 0, FilterMode = AutoCompleteFilterMode.Contains,
                ItemsSource = uniforms, Text = node.Settings.GetValueOrDefault("Property", uniforms.FirstOrDefault() ?? "")
            };
            properties.Children.Add(new InspectorRow(UiLanguage.Resource("GraphMaterialProperty"), parameterName));
        }
        var kind = node.Kind switch
        {
            "GraphInput" when !node.Settings.ContainsKey("Role") &&
                node.Ports is [{ Type: "Audio" or "Layer" or "Notes" or "Texture2D" }] => InputAssetKind(node),
            "Audio" => AssetKind.Audio,
            "Midi" => AssetKind.Midi,
            "Image" => AssetKind.Image,
            _ => (AssetKind?)null
        };
        var asset = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        if (node.Kind is "Marker" or "OnMarker" or "VfxMarker")
        {
            asset.Items.Add(Choice("GraphInstanceBinding"));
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
            properties.Children.Add(new InspectorRow(UiLanguage.Resource("GraphTimelineMarker"), asset));
        }
        if (kind.HasValue)
        {
            asset.Items.Add(Choice("GraphInstanceBinding"));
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
            var row = new InspectorRow(UiLanguage.Resource("GraphBoundAsset"), DraftPicker(asset, nameof(VisualNode.AssetId)));
            if (node.Kind == "GraphInput")
            {
                interfaceType.SelectionChanged += (_, _) => row.IsVisible = Equals(interfaceType.SelectedItem, node.Ports[0].Type);
            }
            properties.Children.Add(row);
        }

        var effect = MusicVisual.Catalog.TryGet(node.Kind, out var visual);
        if (effect || node.Kind is "Map" or "Spectrum" or "DualSpectrum" or "Energy" or "Waveform" or "Code"
            or "Shader" or "Bars" or "Notes" or "Particles" or "Backdrop")
        {
            var drag = new NumericDragLabel(gain, .01);
            Drag(drag, (n, v) => n with { Gain = v });
            drag.Culture = CultureInfo.CurrentCulture;
            properties.Children.Add(new InspectorRow(UiLanguage.Resource("GraphGain"), gain, drag: drag));
        }
        if (effect || node.Kind is "Shader" or "Bars" or "Notes" or "Particles" or "Backdrop")
        {
            properties.Children.Add(new InspectorRow(UiLanguage.Resource("GraphColor"), color));
        }
        var variable = new NodeNameEditor(NodeInputs.Name(node), NodeLabels.VariableId(node));
        if (NodeInputs.HasName(node.Kind))
        {
            properties.Children.Add(new InspectorRow(
                UiLanguage.Resource(node.Kind is "LoopInput" or "For" ? "GraphLoopName" : "GraphVariableName"), variable.Input));
        }
        var backdrop = node.Kind == "Backdrop";
        var options = backdrop ? Backdrop.Modes : NodeInputs.Operations(node.Kind);
        var operation = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
        var secondary = InspectorRow.ColorValue(node.Settings.GetValueOrDefault("SecondaryColor", "#A88CFF"), allowAlpha: false);
        if (options.Count > 0)
        {
            var selected = backdrop ? node.Settings.GetValueOrDefault("Mode", "Aurora") : NodeInputs.Operation(node);
            foreach (var key in options.Keys)
            {
                var choice = Choice(NodeLabels.OperationId(node.Kind, key));
                choice.Tag = key;
                operation.Items.Add(choice);
                if (key == selected)
                {
                    operation.SelectedItem = choice;
                }
            }
            var labelId = backdrop ? "GraphBackdrop" : node.Kind == "Remap" ? "GraphCurve" : "NodeOperation";
            properties.Children.Add(new InspectorRow(UiLanguage.Resource(labelId), operation));
        }
        if (backdrop)
        {
            properties.Children.Add(new InspectorRow(UiLanguage.Resource("GraphSecondaryColor"), secondary));
        }
        var parameters = new Dictionary<string, (TextBox Input, UiLabel Label)>();
        void AddParameter(string id, UiLabel label, double initial)
        {
            var input = new TextBox
            {
                Text = node.Settings.GetValueOrDefault(id, initial.ToString("R", CultureInfo.InvariantCulture))
            };
            parameters.Add(id, (input, label));
            var drag = new NumericDragLabel(input, id == "Speed" ? 1 : .01) { Minimum = id == "Speed" ? .01 : 0 };
            Drag(drag, (n, v) => n with { Settings = new(n.Settings) { [id] = v.ToString("R", CultureInfo.InvariantCulture) } });
            properties.Children.Add(new InspectorRow(label, input, drag: drag));
        }

        if (visual is { Anchor: true })
        {
            var x = new TextBox { Text = node.Settings.GetValueOrDefault("AnchorX", "0.5") };
            var y = new TextBox { Text = node.Settings.GetValueOrDefault("AnchorY", "0.5") };
            var anchor = new VectorEditor(x, y, .005);
            foreach (var (id, input, drag) in new[] { ("AnchorX", x, anchor.XLabel), ("AnchorY", y, anchor.YLabel) })
            {
                parameters.Add(id, (input, UiLanguage.Resource("Channel" + id)));
                drag.Minimum = 0;
                drag.Maximum = 1;
                Drag(drag, (n, v) => n with { Settings = new(n.Settings) { [id] = v.ToString("R", CultureInfo.InvariantCulture) } });
            }
            properties.Children.Add(new InspectorRow(UiLanguage.Resource("ChannelAnchor"), anchor));
            if (visual.Scroll)
            {
                AddParameter("Speed", UiLanguage.Resource("GraphSpeed"), 300);
            }
            if (visual.SwitchLayout)
            {
                AddParameter("SwitchTime", UiLanguage.Resource("GraphLayoutSwitch"), 0);
            }
        }
        TextBox? style = null;
        if (effect)
        {
            style = new TextBox
            {
                Name = "NoteStyle", AcceptsReturn = true, MinHeight = 90, MaxHeight = 240,
                TextWrapping = TextWrapping.Wrap, Text = node.Settings.GetValueOrDefault(nameof(NoteStyle), "")
            };
            properties.Children.Add(new InspectorSection(UiLanguage.Resource("GroupAdvancedStyle"), style));
        }
        if (node.Kind is "Code" or "Draw" or "Shader")
        {
            if (node.ScriptId.HasValue)
            {
                var scripts = Document.Scripts.Where(script => script.IsNode && script.Kind == node.Kind);
                var script = References("InspectorNodeScript", scripts.Select(s => (s.Id, s.Label)), node.ScriptId);
                properties.Children.Add(new InspectorRow(UiLanguage.Resource("AssetScripts"),
                    DraftPicker(script, nameof(VisualNode.ScriptId))));
            }
        }
        var ports = node.Ports.Where(p => !p.IsOutput && p.Widget != "hide" &&
            (p.Type is "Number" or "Vector2" || NodeInputs.SupportsChannels(node, p))).ToArray();
        var channels = new Dictionary<string, TextBox>();
        var editors = new Dictionary<string, TextBox>();
        if (ports.Length > 0)
        {
            Section("Properties", UiLanguage.Resource("GraphParameters"));
            var defaults = node.Kind is "Code" or "Draw"
                ? ScriptLanguage.Analyze(node.Source).Ports.Where(p => !p.IsOutput).DistinctBy(p => p.Id)
                    .ToDictionary(p => p.Id, p => p.DefaultValue.ToString("R", CultureInfo.InvariantCulture))
                : [];
            var wired = GraphData.Connections.Where(edge => edge.To == node.Id).Select(edge => edge.Input).ToHashSet();
            TextBox Field(NodePort port, bool connected)
            {
                var input = new TextBox { IsEnabled = !connected };
                if (connected)
                {
                    UiLanguage.Bind(input, TextBox.TextProperty, "GraphConnected");
                    return input;
                }
                input.Text = NodeInputs.Text(node, port.Id);
                if (port.DefaultValue.HasValue)
                {
                    input.PlaceholderText = port.DefaultValue.Value.ToString("R", CultureInfo.InvariantCulture);
                }
                else if (defaults.TryGetValue(port.Id, out var initial))
                {
                    input.PlaceholderText = initial;
                }
                else
                {
                    var hint = NodeInputs.UsesClock(node, port.Id) ? "GraphAnimationTime" :
                        port.Id is "pivotX" or "pivotY" ? "GraphCanvasCenter" : "NodeDefault";
                    UiLanguage.Bind(input, TextBox.PlaceholderTextProperty, hint);
                }
                editors[port.Id] = input;
                return input;
            }

            void BindPort(NumericDragLabel title, string id)
            {
                title.Fallback = () => NumberFallback(node, id);
                title.Minimum = NodeInputs.ClampDrag(node, id, double.MinValue);
                title.Maximum = NodeInputs.ClampDrag(node, id, double.MaxValue);
                Drag(title, (n, v) => NodeInputs.WithValue(n, id, v.ToString("R", CultureInfo.InvariantCulture)));
            }
            foreach (var port in ports)
            {
                var connected = wired.Contains(port.Id);
                if (port.Type is "Vector3" or "Vector4")
                {
                    var box = new TextBox { Name = "GraphChannels_" + port.Id, IsEnabled = !connected };
                    if (connected)
                    {
                        UiLanguage.Bind(box, TextBox.TextProperty, "GraphConnected");
                    }
                    else
                    {
                        box.Text = node.Settings.GetValueOrDefault(port.Id, "");
                        box.PlaceholderText = port.ExtendedDefaultValue is { } initial ? GraphInputDefaults.Format(initial) : port.Type;
                        channels.Add(port.Id, box);
                    }
                    properties.Children.Add(new InspectorRow(PortLabel(node, port), box));
                }
                else if (port.Type == "Vector2")
                {
                    var axes = NodeInputs.Components(node, port);
                    var pair = new VectorEditor(Field(axes[0], connected || wired.Contains(axes[0].Id)),
                        Field(axes[1], connected || wired.Contains(axes[1].Id)), NodeInputs.DragStep(node, axes[0].Id));
                    BindPort(pair.XLabel, axes[0].Id);
                    BindPort(pair.YLabel, axes[1].Id);
                    properties.Children.Add(new InspectorRow(PortLabel(node, port), pair));
                }
                else
                {
                    var input = Field(port, connected);
                    var drag = new NumericDragLabel(input, NodeInputs.DragStep(node, port.Id)) { IsEnabled = !connected };
                    BindPort(drag, port.Id);
                    properties.Children.Add(new InspectorRow(PortLabel(node, port), input, drag: drag));
                }
            }
        }
        var shaderSettings = node.Kind == "GraphInput" && (editor.Canvas.Mode is GraphKind.Property or GraphKind.Script ||
                node.Ports[0].Type is "Vector3" or "Vector4")
            ? ShaderNodeFields(node) : null;
        VisualNode ReadProperties()
        {
            var scale = ReadNumericProperty(gain.Text, UiLanguage.Get("GraphGain"), true);
            var settings = new Dictionary<string, string>(node.Settings);
            foreach (var (id, parameter) in parameters)
            {
                var value = ReadNumericProperty(parameter.Input.Text, parameter.Label.ToString(), effect);
                if (effect)
                {
                    ValidateEffectParameter(id, value);
                }
                settings[id] = value.ToString("R", CultureInfo.InvariantCulture);
            }
            if (NodeInputs.HasName(node.Kind) && variable.Value != NodeInputs.Name(node))
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(variable.Value, UiLanguage.Get("SequenceName"));
                settings["Name"] = variable.Value.Trim();
            }
            if (options.Count > 0)
            {
                settings[backdrop ? "Mode" : "Operation"] = (operation.SelectedItem as ComboBoxItem)?.Tag as string
                    ?? throw new InvalidDataException(UiLanguage.Get("GraphInvalidOption"));
            }
            if (backdrop)
            {
                settings["SecondaryColor"] = $"#{Color.Parse(secondary.Text!).ToUInt32() & 0xFFFFFF:X6}";
            }
            if (style is not null)
            {
                if (string.IsNullOrWhiteSpace(style.Text))
                {
                    settings.Remove(nameof(NoteStyle));
                }
                else
                {
                    settings[nameof(NoteStyle)] = style.Text;
                    try
                    {
                        _ = NoteStyle.Read(settings);
                    }
                    catch (InvalidDataException error)
                    {
                        throw new InvalidDataException(UiLanguage.Get("GroupStyleInvalid"), error);
                    }
                }
            }
            if (parameterName is not null)
            {
                if (string.IsNullOrWhiteSpace(parameterName.Text))
                {
                    throw new InvalidDataException(UiLanguage.Get("GraphMaterialPropertyRequired"));
                }
                settings["Property"] = parameterName.Text.Trim();
            }
            var updated = draftReference with { Settings = settings };
            foreach (var (id, input) in editors.Where(pair => pair.Value.IsEnabled))
            {
                if (input.Text != NodeInputs.Text(node, id))
                {
                    updated = NodeInputs.WithValue(updated, id, input.Text ?? "");
                }
            }
            foreach (var (id, input) in channels)
            {
                if (input.Text != node.Settings.GetValueOrDefault(id, ""))
                {
                    updated = NodeInputs.WithChannels(updated, id, input.Text ?? "");
                }
            }
            var nodeName = name.Value;
            ArgumentException.ThrowIfNullOrWhiteSpace(nodeName, UiLanguage.Get("GraphNodeName"));
            if (node.Kind is "GraphInput" or "GraphOutput")
            {
                var type = (string)interfaceType.SelectedItem!;
                var value = node.Kind == "GraphInput" && type == "Number"
                    ? ReadNumericProperty(initialValue.Text, UiLanguage.Get("GraphDefaultNumber"), false) : 0;
                updated = updated with
                {
                    Ports = node.Kind == "GraphInput" && type == "Vector2"
                        ? Subgraphs.Port(true, nodeName, type, node.X, node.Y, new Vector2(
                            ReadNumericProperty(initialX.Text, "X", false), ReadNumericProperty(initialY.Text, "Y", false))).Ports
                        : node.Kind == "GraphInput" ? GraphModes.Input(nodeName, type, node.X, node.Y, value).Ports
                            : GraphModes.Output(nodeName, type, node.X, node.Y).Ports
                };
            }
            if (node.Kind is "SetVariable" or "GetVariable")
            {
                updated = NodeInputs.WithVariableType(updated, (string)interfaceType.SelectedItem!);
            }
            return updated with
            {
                Label = nodeName, Gain = scale, Color = Color.Parse(color.Text!).ToUInt32(),
                MaterialId = material is null ? node.MaterialId : (material.SelectedItem as ComboBoxItem)?.Tag as Guid?,
                AssetId = kind.HasValue || node.Kind is "Marker" or "OnMarker" or "VfxMarker" ? (asset.SelectedItem as ComboBoxItem)?.Tag as Guid? : node.AssetId
            };
        }

        properties.Children.Add(Button(UiLanguage.Resource("Properties"), () => _ = RunAsync(() =>
        {
            var updated = ReadProperties();
            ReplaceNode(shaderSettings?.Invoke(updated) ?? updated);
            return Task.CompletedTask;
        }), true));

        if (node.Kind == "NoteGroups")
        {
            AddGroupActions(properties, CurrentDefinition!, node, null, scheme =>
            {
                // Commit only the grouping scheme and keep pending property edits.
                committingNodeField = node.Id;
                try
                {
                    node = node with { GroupScheme = scheme };
                    ReplaceNode(node);
                }
                finally
                {
                    committingNodeField = null;
                }
            });
        }

        Connections(node);
    }

    private static double ReadNumericProperty(string? text, string label, bool singlePrecision)
    {
        if ((!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var number) &&
             !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out number)) ||
            !double.IsFinite(number) || singlePrecision && !float.IsFinite((float)number))
        {
            throw new ArgumentException(UiLanguage.Format("GraphNumericRequired", label));
        }
        return number;
    }

    private static void ValidateEffectParameter(string id, double value)
    {
        switch (id)
        {
            case "AnchorX" or "AnchorY" when value is < 0 or > 1:
                throw new ArgumentException(UiLanguage.Get("GraphInvalidAnchor"));
            case "SwitchTime" when value < 0:
                throw new ArgumentException(UiLanguage.Get("GraphInvalidLayoutSwitch"));
            case "Speed" when (float)value <= 0:
                throw new ArgumentException(UiLanguage.Get("GraphInvalidSpeed"));
        }
    }
}
