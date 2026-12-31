using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using CommunityToolkit.Mvvm.Input;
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
    private readonly ScrollViewer mainInspectorPage = WorkbenchTemplates.InspectorPage();
    private StackPanel mainProperties => (StackPanel)mainInspectorPage.Content!;
    private StackPanel properties => cardFields ?? buildingInspector?.Fields ?? mainProperties;
    private Guid? selectedNode;
    private Guid? committingNodeField;

    private NodeGraph GraphData => NavigatedGraph ??
        Subgraphs.Refresh(CurrentDefinition?.Graph ?? emptyGraph.Graph, Document.Graphs);

    private void InitializeGraph()
    {
        assets.Model.GraphRequested += OpenGraphFile;
        assets.NewEffectRequested += kind => _ = RunAsync(() => CreateGraphAsync(false, kind));
        assets.CopyGraphRequested += id => _ = RunAsync(() => CopyGraphAsync(id));
        saved = Document;
        InitializeSubgraphs();
        InitializeBlackboard();
        Window.SetPanel(WorkbenchPanel.Graph, editor);
        Window.SetPanel(WorkbenchPanel.Properties, InspectorScroll(mainInspectorPage, null));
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
        editor.Canvas.Scripts = Document.Scripts;
        editor.Canvas.TimeRate = Document.FrameRate;
        if (NavigatedGraph is null)
        {
            editor.SetGraph(RefreshNavigation());
        }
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

        var types = node.Kind switch
        {
            "SetVariable" or "GetVariable" => editor.InputTypes.Where(LogicGraphs.Types.Contains).ToArray(),
            "GraphInput" => editor.InputTypes,
            "GraphOutput" => GraphModes.OutputTypes(editor.Canvas.Mode),
            _ => Array.Empty<string>()
        };
        var draft = new NodeInspectorDraft(node, types);
        InspectorRow NodeField(string field)
        {
            var row = WorkbenchTemplates.NodeField(draft, field);
            properties.Children.Add(row);
            return row;
        }
        NumericDragLabel Number(string field, double step)
        {
            var row = NodeField(field);
            if (row.Editor is VideoTimeDrawer time)
            {
                time.Rate = VideoFormats.FormatRate(Document.FrameRate);
            }
            return row.EnableDrag((TextBox)row.Editor!, step);
        }

        Section("Properties", UiLanguage.Resource(NodeLabels.KindId(node.Kind)),
            WorkbenchIcon.Button("Close", "ClearSelection", editor.ClearSelection));
        var name = WorkbenchTemplates.NodeField(draft, "Name");
        name.AttachedToVisualTree += (_, _) =>
        {
            UiLanguage.Changed += draft.RefreshNames;
            draft.RefreshNames();
        };
        name.DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= draft.RefreshNames;
        properties.Children.Add(name);
        if (node.Kind is "GraphInput" or "GraphOutput" or "SetVariable" or "GetVariable")
        {
            NodeField("PortType");
        }
        if (node.Kind == "GraphInput")
        {
            var drag = Number("Number", .01);
            var defaults = (VectorEditor)NodeField("DefaultVector").Editor!;
            Drag(drag, (n, v) => n with { Ports = [n.Ports[0] with { DefaultValue = v }] });
            void Component(NumericDragLabel axis, int index) => Drag(axis, (n, v) =>
            {
                var port = n.Ports[0];
                var value = (port.VectorDefaultValue ?? default).WithComponent(index, v);
                return n with { Ports = [port with { VectorDefaultValue = value }] };
            });
            Component(defaults.XLabel, 0);
            Component(defaults.YLabel, 1);
            void RefreshType() => drag.IsEnabled = defaults.XLabel.IsEnabled = defaults.YLabel.IsEnabled = draft.OriginalType;
            RefreshType();
            draft.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(draft.OriginalType))
                {
                    RefreshType();
                }
            };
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
                draft.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(draft.OriginalType))
                    {
                        row.IsVisible = draft.OriginalType;
                    }
                };
            }
            properties.Children.Add(row);
        }

        var effect = MusicVisual.Catalog.TryGet(node.Kind, out var visual);
        if (effect || node.Kind is "Map" or "Spectrum" or "DualSpectrum" or "Energy" or "Waveform" or "Code"
            or "Shader" or "Bars" or "Notes" or "Particles" or "Backdrop")
        {
            var drag = Number("Gain", .01);
            Drag(drag, (n, v) => n with { Gain = v });
            drag.Culture = CultureInfo.CurrentCulture;
        }
        if (effect || node.Kind is "Shader" or "Bars" or "Notes" or "Particles" or "Backdrop")
        {
            ColorEditing.ColorField.Attach((TextBox)NodeField("Color").Editor!, true);
        }
        if (NodeInputs.HasName(node.Kind))
        {
            var variable = NodeField("Variable");
            if (node.Kind is "LoopInput" or "For")
            {
                UiLanguage.Bind(variable, InspectorRow.TitleProperty, "GraphLoopName");
            }
        }
        var backdrop = node.Kind == "Backdrop";
        var options = backdrop ? Backdrop.Modes : NodeInputs.Operations(node.Kind);
        ComboBox? operation = null;
        if (options.Count > 0)
        {
            var operationRow = WorkbenchTemplates.NodeOperation();
            operation = (ComboBox)operationRow.Editor!;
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
            UiLanguage.Bind(operationRow, InspectorRow.TitleProperty, labelId);
            properties.Children.Add(operationRow);
        }
        if (backdrop)
        {
            ColorEditing.ColorField.Attach((TextBox)NodeField("Secondary").Editor!, false);
        }
        void ParameterDrag(string id, NumericDragLabel drag)
        {
            drag.Minimum = id == "Speed" ? .01 : 0;
            drag.Maximum = id is "AnchorX" or "AnchorY" ? 1 : double.MaxValue;
            Drag(drag, (n, v) => n with { Settings = new(n.Settings) { [id] = v.ToString("R", CultureInfo.InvariantCulture) } });
        }
        if (visual is { Anchor: true })
        {
            var anchor = (VectorEditor)NodeField("Anchor").Editor!;
            ParameterDrag("AnchorX", anchor.XLabel);
            ParameterDrag("AnchorY", anchor.YLabel);
            if (visual.Scroll)
            {
                ParameterDrag("Speed", Number("Speed", 1));
            }
            if (visual.SwitchLayout)
            {
                ParameterDrag("SwitchTime", Number("SwitchTime", .01));
            }
        }
        if (effect)
        {
            properties.Children.Add(WorkbenchTemplates.NodeStyle(draft));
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
                var text = NodeInputs.Text(node, port.Id);
                if (NodeInputs.IsTime(node, port))
                {
                    input = new VideoTimeDrawer { Draft = text, Rate = VideoFormats.FormatRate(Document.FrameRate) };
                }
                else
                {
                    input.Text = text;
                }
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
                if (input is VideoTimeDrawer && VideoTime.TryParse(input.PlaceholderText, out var fallback))
                {
                    input.PlaceholderText = fallback.Format();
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
                    if (input is VideoTimeDrawer drawer)
                    {
                        drag.Minimum = port.Minimum ?? drag.Minimum;
                        drag.Maximum = port.Maximum ?? drag.Maximum;
                        drawer.Drag = drag;
                    }
                    properties.Children.Add(new InspectorRow(PortLabel(node, port), input, drag: drag,
                        minimumEditorWidth: input is VideoTimeDrawer ? 126 : 0));
                }
            }
        }
        var shaderSettings = node.Kind == "GraphInput" && (editor.Canvas.Mode is GraphKind.Property or GraphKind.Script ||
                node.Ports[0].Type is "Vector3" or "Vector4")
            ? ShaderNodeFields(node) : null;
        VisualNode ReadProperties()
        {
            var scale = ReadNumericProperty(draft.Gain, UiLanguage.Get("GraphGain"), true);
            var settings = new Dictionary<string, string>(node.Settings);
            void Parameter(string id, string text, string label)
            {
                var value = ReadNumericProperty(text, UiLanguage.Get(label), effect);
                ValidateEffectParameter(id, value);
                settings[id] = value.ToString("R", CultureInfo.InvariantCulture);
            }
            if (visual is { Anchor: true })
            {
                Parameter("AnchorX", draft.AnchorX, "ChannelAnchorX");
                Parameter("AnchorY", draft.AnchorY, "ChannelAnchorY");
                if (visual.Scroll)
                {
                    Parameter("Speed", draft.Speed, "GraphSpeed");
                }
                if (visual.SwitchLayout)
                {
                    Parameter("SwitchTime", draft.SwitchTime, "GraphLayoutSwitch");
                }
            }
            var variable = draft.Variable;
            if (NodeInputs.HasName(node.Kind) && variable.Value != NodeInputs.Name(node))
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(variable.Value, UiLanguage.Get("SequenceName"));
                settings["Name"] = variable.Value.Trim();
            }
            if (options.Count > 0)
            {
                settings[backdrop ? "Mode" : "Operation"] = (operation?.SelectedItem as ComboBoxItem)?.Tag as string
                    ?? throw new InvalidDataException(UiLanguage.Get("GraphInvalidOption"));
            }
            if (backdrop)
            {
                settings["SecondaryColor"] = $"#{Color.Parse(draft.Secondary).ToUInt32() & 0xFFFFFF:X6}";
            }
            if (effect)
            {
                if (string.IsNullOrWhiteSpace(draft.Style))
                {
                    settings.Remove(nameof(NoteStyle));
                }
                else
                {
                    settings[nameof(NoteStyle)] = draft.Style;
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
                var text = input is VideoTimeDrawer time ? time.Draft : input.Text;
                if (text != NodeInputs.Text(node, id))
                {
                    if (input is VideoTimeDrawer drawer)
                    {
                        var port = ports.Single(p => p.Id == id);
                        text = drawer.InvariantSeconds(port.Minimum, port.Maximum);
                    }
                    updated = NodeInputs.WithValue(updated, id, text ?? "");
                }
            }
            foreach (var (id, input) in channels)
            {
                if (input.Text != node.Settings.GetValueOrDefault(id, ""))
                {
                    updated = NodeInputs.WithChannels(updated, id, input.Text ?? "");
                }
            }
            var nodeName = draft.Name.Value;
            ArgumentException.ThrowIfNullOrWhiteSpace(nodeName, UiLanguage.Get("GraphNodeName"));
            if (node.Kind is "GraphInput" or "GraphOutput")
            {
                var type = draft.SelectedType!;
                var value = node.Kind == "GraphInput" && type == "Number"
                    ? ReadNumericProperty(draft.DefaultValue, UiLanguage.Get("GraphDefaultNumber"), false) : 0;
                updated = updated with
                {
                    Ports = node.Kind == "GraphInput" && type == "Vector2"
                        ? Subgraphs.Port(true, nodeName, type, node.X, node.Y, new Vector2(
                            ReadNumericProperty(draft.DefaultX, "X", false), ReadNumericProperty(draft.DefaultY, "Y", false))).Ports
                        : node.Kind == "GraphInput" ? GraphModes.Input(nodeName, type, node.X, node.Y, value).Ports
                            : GraphModes.Output(nodeName, type, node.X, node.Y).Ports
                };
            }
            if (node.Kind is "SetVariable" or "GetVariable")
            {
                updated = NodeInputs.WithVariableType(updated, draft.SelectedType!);
            }
            return updated with
            {
                Label = nodeName, Gain = scale, Color = Color.Parse(draft.Color).ToUInt32(),
                MaterialId = material is null ? node.MaterialId : (material.SelectedItem as ComboBoxItem)?.Tag as Guid?,
                AssetId = kind.HasValue || node.Kind is "Marker" or "OnMarker" or "VfxMarker" ? (asset.SelectedItem as ComboBoxItem)?.Tag as Guid? : node.AssetId
            };
        }

        draft.Apply = new RelayCommand(() => _ = RunAsync(() =>
        {
            var updated = ReadProperties();
            ReplaceNode(shaderSettings?.Invoke(updated) ?? updated);
            return Task.CompletedTask;
        }));
        properties.Children.Add(WorkbenchTemplates.ApplyNode(draft));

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
