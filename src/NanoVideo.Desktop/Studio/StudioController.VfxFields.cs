using System.Globalization;
using Avalonia.Controls;
using Avalonia.Media;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void VfxInputType(GraphAsset graph, VisualNode node)
    {
        var types = GraphModes.InputTypes(GraphKind.Vfx).ToArray();
        var original = Array.IndexOf(types, node.Ports[0].Type);
        var picker = new ComboBox
        {
            Name = "Vfx_inputType", ItemsSource = types, SelectedIndex = original,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch
        };
        var apply = WorkbenchIcon.Button("Check", "Apply", () => _ = RunAsync(() =>
        {
            if (picker.SelectedItem is not string type || type == node.Ports[0].Type || CurrentDefinition != graph)
            {
                return Task.CompletedTask;
            }
            if (InputUsedExternally(node.Id))
            {
                return OfferRebindingAsync(node);
            }
            var updated = node with
            {
                Ports = GraphModes.Input(node.Label, type, node.X, node.Y).Ports,
                AssetId = null
            };
            UpdateVfxNode(graph, updated);
            return Task.CompletedTask;
        }));
        apply.IsVisible = false;
        picker.SelectionChanged += (_, _) => apply.IsVisible = picker.SelectedIndex >= 0 && picker.SelectedIndex != original;
        Grid.SetColumn(apply, 1);
        properties.Children.Add(new InspectorRow(UiLanguage.Resource("GraphPortType"), new Grid
        {
            ColumnDefinitions = new("*,Auto"), Children = { picker, apply }
        }));
    }

    private void VfxPublicInput(GraphAsset graph, VisualNode node, bool readOnly)
    {
        if (node.Ports is not [var port])
        {
            properties.Children.Add(InspectorRow.Description(UiLanguage.Resource("GraphInvalidInterface")));
            return;
        }
        var key = $"Input_{node.Id:N}";
        if (port.Type == "Number")
        {
            VfxNumber(graph, node, port, node.Label, key);
        }
        else if (port.Type == "Vector2")
        {
            VfxVector(graph, node, port, node.Label, key);
        }
        else if (port.Type is "Layer" or "Notes")
        {
            VfxSourcePicker(graph, node, node.Label, key, readOnly);
        }
        else
        {
            properties.Children.Add(new InspectorRow(node.Label, port.Type));
        }
    }

    private void VfxPort(GraphAsset graph, VisualNode node, NodePort port, bool readOnly)
    {
        var title = PortLabel(node, port);
        Connection? Wire(string key) => graph.Graph.Connections.FirstOrDefault(edge => edge.To == node.Id &&
            edge.Input == key);
        var wire = Wire(port.Id);
        if (port.Type is "Layer" or "Material" or "Notes" && VfxSlot(graph, node, port, wire, readOnly))
        {
            return;
        }
        if (wire is not null)
        {
            if (port.Type == "VfxColor" &&
                graph.Graph.Nodes.FirstOrDefault(item => item.Id == wire.From) is { Kind: "VfxColor" } color &&
                IsInlineSource(graph.Graph, color) && !graph.Graph.Connections.Any(item => item.To == color.Id))
            {
                VfxColor(graph, node, port, title, color);
                return;
            }
            VfxConnection(graph, wire, title);
            return;
        }
        if (port.Type == "Vector2")
        {
            var axes = NodeInputs.Components(node, port);
            if (axes.Any(axis => Wire(axis.Id) is not null))
            {
                foreach (var axis in axes)
                {
                    var axisTitle = new UiLabel(() => $"{title} {axis.Name}");
                    if (Wire(axis.Id) is { } axisWire)
                    {
                        VfxConnection(graph, axisWire, axisTitle);
                    }
                    else
                    {
                        VfxNumber(graph, node, axis, axisTitle, port.Id + "_" + axis.Name);
                    }
                }
            }
            else
            {
                VfxVector(graph, node, port, title, port.Id);
            }
        }
        else if (port.Type == "Number")
        {
            VfxNumber(graph, node, port, title, port.Id);
        }
        else if (port.Type == "VfxColor")
        {
            VfxColor(graph, node, port, title);
        }
        else if (port.Type is "VfxSource" or "VfxSpawn" or "VfxParticles")
        {
            properties.Children.Add(new InspectorRow(title, UiLanguage.Resource("VfxStageMissing",
                NodeLabels.Title(node), title)));
        }
        else if (port.Type == "VfxForce")
        {
            properties.Children.Add(new InspectorRow(title, UiLanguage.Resource("SequenceUnbound")));
        }
    }

    private void VfxNumber(GraphAsset graph, VisualNode node, NodePort port, UiLabel title, string name)
    {
        var initial = port.IsOutput ? port.DefaultValue ?? 0 : NodeInputs.Value(node, port.Id);
        var count = node.Kind == "VfxEmit" && port.Id is "burst" or "capacity" or "seed" or "events" or "perEvent";
        var min = port.Minimum ?? (count ? int.MinValue : double.MinValue);
        var max = port.Maximum ?? (count ? int.MaxValue : double.MaxValue);
        if (node.Kind == "VfxInitialize" && port.Id == "life")
        {
            min = Math.Max(double.Epsilon, min);
        }
        void Write(double value)
        {
            if (value == initial)
            {
                return;
            }
            if (!double.IsFinite(value) || value < min || value > max)
            {
                throw new InvalidDataException(UiLanguage.Format("VfxInvalidInput", NodeLabels.Title(node), title));
            }
            var updated = port.IsOutput ? node with { Ports = [port with { DefaultValue = value }] } :
                NodeInputs.WithValue(node, port.Id, value.ToString("R", CultureInfo.InvariantCulture));
            UpdateVfxNode(graph, updated);
        }

        if (node.Kind == "VfxCollision" && port.Id is "bounds" or "kill")
        {
            var check = new CheckBox { Name = "Vfx_" + name, IsChecked = initial >= .5 };
            check.Click += (_, _) => _ = RunAsync(() =>
            {
                Write(check.IsChecked == true ? 1 : 0);
                return Task.CompletedTask;
            });
            properties.Children.Add(new InspectorRow(title, check));
            return;
        }

        var step = count || port.Id is "rate" or "bpm" ? 1 :
            port.Id is "radius" or "radiusSpread" ? .001 : NodeInputs.DragStep(node, port.Id);
        var input = new TextBox { Name = "Vfx_" + name, Text = initial.ToString("R"), MinWidth = 36 };
        var drag = new NumericDragLabel(input, step) { Minimum = min, Maximum = max };
        BindSequenceDrag(drag, Write);
        SequenceText(title, input.Text ?? "", text => Write(ReadNumericProperty(text, title.ToString(), false)),
            input: input, drag: drag);
    }

    private void VfxVector(GraphAsset graph, VisualNode node, NodePort port, UiLabel title, string name)
    {
        var axes = NodeInputs.Components(node, port);
        var initial = port.IsOutput ? port.VectorDefaultValue ?? default :
            new Vector2(NodeInputs.Value(node, axes[0].Id), NodeInputs.Value(node, axes[1].Id));
        var grid = SequenceVector(title, initial, value =>
        {
            if (value != initial)
            {
                var next = port.IsOutput ? node with { Ports = [port with { VectorDefaultValue = value }] } :
                    NodeInputs.WithVector(node, port.Id, value);
                UpdateVfxNode(graph, next);
            }
        }, port.Id);
        var labels = grid.Children.OfType<VectorEditor>().Single().Labels;
        labels[0].Input.Name = "Vfx_" + name + "_X";
        labels[1].Input.Name = "Vfx_" + name + "_Y";
    }

    private void VfxColor(GraphAsset graph, VisualNode node, NodePort port, UiLabel title, VisualNode? source = null)
    {
        var start = port.Id == "startColor";
        var initial = source is not null ? ReadColor(source) : start ? node.Color : InheritedColor() & 0x00FFFFFFu;
        var input = InspectorRow.ColorValue($"#{initial:X8}");
        input.Name = "Vfx_" + port.Id;
        SequenceText(title, input.Text ?? "", text =>
        {
            var color = Color.Parse(text);
            if (color.ToUInt32() == initial)
            {
                return;
            }
            if (start && source is null)
            {
                UpdateVfxNode(graph, node with { Color = color.ToUInt32() });
                return;
            }
            var target = source ?? NewVfxSource(graph.Graph, node, "VfxColor");
            var next = target with { Settings = new(target.Settings) };
            // A swatch edit must not quantize the untouched numeric channels on an existing node.
            void SetChannel(string id, byte value)
            {
                if (ReadChannel(target, id) != value)
                {
                    next.Settings[id] = (value / 255d).ToString("R", CultureInfo.InvariantCulture);
                }
            }
            SetChannel("red", color.R);
            SetChannel("green", color.G);
            SetChannel("blue", color.B);
            SetChannel("alpha", color.A);
            if (source is null)
            {
                ConnectVfxSource(graph, node, port, next);
            }
            else
            {
                UpdateVfxNode(graph, next);
            }
        }, input: input);

        uint InheritedColor()
        {
            var wire = graph.Graph.Connections.FirstOrDefault(edge => edge.To == node.Id && edge.Input == "startColor");
            return wire is not null && graph.Graph.Nodes.FirstOrDefault(item => item.Id == wire.From) is { Kind: "VfxColor" } color &&
                !graph.Graph.Connections.Any(edge => edge.To == color.Id) ? ReadColor(color) : node.Color;
        }

        static uint ReadChannel(VisualNode color, string id) =>
            (uint)Math.Round(Math.Clamp(NodeInputs.Value(color, id), 0, 1) * 255);

        static uint ReadColor(VisualNode color) => ReadChannel(color, "alpha") << 24 | ReadChannel(color, "red") << 16 |
            ReadChannel(color, "green") << 8 | ReadChannel(color, "blue");
    }
}
