using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void ShaderSetting(VisualNode node, string key, Action<VisualNode> save, string? hint = null)
    {
        var field = "ShaderField" + key;
        var current = node.Settings.GetValueOrDefault(key, "");
        var input = new TextBox { Name = field, Text = current, PlaceholderText = hint };
        SequenceText(UiLanguage.Resource(field), current, text => save(ShaderNodeEdits.Setting(node, key, text)),
            input: input);
    }

    private ComboBox ShaderChoice(UiLabel title, string name, IEnumerable<string> options, string value, Action<string> set,
        Func<string, UiLabel>? label = null)
    {
        var keys = options.Append(value).Distinct().ToArray();
        UiLabel Text(string key) => label is not null ? label(key) : key == "" ? UiLanguage.Resource("MaterialAutomatic") : key;
        var selected = Array.IndexOf(keys, value);
        var choice = new ComboBox
        {
            Name = name, ItemsSource = keys.Select(key => Text(key).ToString()).ToArray(),
            SelectedIndex = selected, HorizontalAlignment = HorizontalAlignment.Stretch
        };
        choice.SelectionChanged += (_, _) =>
        {
            if (choice.SelectedIndex < 0 || choice.SelectedIndex == selected)
            {
                return;
            }
            var before = Document;
            try
            {
                set(keys[choice.SelectedIndex]);
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or ArgumentException)
            {
                transport.Status = ex.Message;
            }
            if (ReferenceEquals(Document, before))
            {
                choice.SelectedIndex = selected;
            }
        };
        properties.Children.Add(new InspectorRow(title, choice));
        return choice;
    }

    private void ShaderInterface(GraphAsset graph, VisualNode node, Action<VisualNode> save, Action<VisualNode> preview)
    {
        if (node.Ports is not [var port])
        {
            properties.Children.Add(InspectorRow.Description(UiLanguage.Resource("GraphInvalidInterface")));
            return;
        }
        var types = node.Kind == "GraphInput" ? GraphModes.InputTypes(graph.Kind) : GraphModes.OutputTypes(graph.Kind);
        var choice = ShaderChoice(UiLanguage.Resource("GraphPortType"), "ShaderPortType", types, port.Type,
            type => save(ShaderNodeEdits.ChangeType(node, type)));
        choice.IsEnabled = !node.Settings.ContainsKey("Role");
        if (node.Kind == "GraphOutput" || !choice.IsEnabled)
        {
            return;
        }
        if (port.Type is "Texture2D" or "StructuredBuffer")
        {
            if (graph.HasTimelineOutput && IsShaderTextureSlot(node))
            {
                ShaderTexturePicker(graph, node, save);
            }
            else if (!graph.HasTimelineOutput)
            {
                properties.Children.Add(InspectorRow.Description(UiLanguage.Resource("ShaderSubgraphSource")));
            }
        }
        else if (GraphInputDefaults.TryGet(node, out var initial))
        {
            var widget = node.Settings.GetValueOrDefault("Widget", "");
            if (initial.Count == 1 && widget is "toggle" or "bool")
            {
                SequenceFlag(UiLanguage.Resource("NodeDefault"), initial.X != 0,
                    flag => save(ShaderNodeEdits.Default(node, new(flag ? 1 : 0))));
            }
            else
            {
                var color = initial.Count == 4 && widget is "" or "color";
                if (color)
                {
                    static byte Channel(double value) => (byte)Math.Round(Math.Clamp(value, 0, 1) * 255);
                    var input = InspectorRow.ColorValue($"#{Channel(initial.W):X2}{Channel(initial.X):X2}{Channel(initial.Y):X2}{Channel(initial.Z):X2}");
                    input.Name = "ShaderDefaultColor";
                    SequenceText(UiLanguage.Resource("SequenceColor"), input.Text!, text =>
                    {
                        var parsed = Color.Parse(text);
                        save(ShaderNodeEdits.Default(node, new(parsed.R / 255d, parsed.G / 255d, parsed.B / 255d, parsed.A / 255d)));
                    }, input: input);
                }
                ShaderNumbers(UiLanguage.Resource(initial.Count == 1 ? "GraphDefaultNumber" : "ShaderFieldDefault"),
                    "ShaderDefault", NumericText(initial), save, preview,
                    values => ShaderNodeEdits.Default(node, ShaderComponents(initial, values)), rgba: color);
            }
        }
        else
        {
            properties.Children.Add(InspectorRow.Description(UiLanguage.Resource("PortInvalidDefault")));
        }
        if (!graph.HasTimelineOutput)
        {
            return;
        }
        ShaderSetting(node, "Name", save, $"nv_p_{node.Id:N}");
        ShaderSetting(node, "Group", save);
        string[] widgets = port.Type switch
        {
            "Number" => ["", "float", "range", "toggle", "hide"],
            "Vector2" => ["", "float2", "hide"],
            "Vector3" => ["", "float3", "hide"],
            "Vector4" => ["", "color", "float4", "hide"],
            _ => ["", "Texture2D", "hide"]
        };
        ShaderChoice(UiLanguage.Resource("ShaderFieldWidget"), "ShaderFieldWidget", widgets,
            node.Settings.GetValueOrDefault("Widget", ""), key => save(ShaderNodeEdits.Setting(node, "Widget", key)));
        if (port.Type == "Number")
        {
            Bound("Min", port.Minimum);
            Bound("Max", port.Maximum);
        }

        void Bound(string key, double? current)
        {
            var field = "ShaderField" + key;
            var initialText = current?.ToString("R", CultureInfo.InvariantCulture) ?? "";
            var input = new TextBox { Name = field, Text = initialText };
            SequenceText(UiLanguage.Resource(field), initialText, text =>
            {
                double? value = text.Length == 0 ? null : ReadNumericProperty(text, UiLanguage.Get(field), true);
                var updated = key == "Min" ? port with { Minimum = value } : port with { Maximum = value };
                if (updated.Minimum > updated.Maximum)
                {
                    throw new InvalidDataException(UiLanguage.Get("PortInvalidDefault"));
                }
                save(node with { Ports = [updated] });
            }, input: input);
        }
    }

    private static string[] NumericText(PropertyValue initial) =>
        Enumerable.Range(0, initial.Count).Select(i => initial[i].ToString("R", CultureInfo.InvariantCulture)).ToArray();

    private static PropertyValue ShaderComponents(PropertyValue initial, string[] values)
    {
        for (var i = 0; i < initial.Count; i++)
        {
            initial = initial.WithComponent(i, ReadNumericProperty(values[i], "XYZW"[i].ToString(), true));
        }
        return initial;
    }

    private void ShaderPortFields(GraphAsset graph, VisualNode node, Action<VisualNode> save, Action<VisualNode> preview)
    {
        var wired = graph.Graph.Connections.Where(edge => edge.To == node.Id).Select(edge => edge.Input).ToHashSet();
        if (node.Kind is "ShaderVector3" or "ShaderVector4" or "CombineVector2")
        {
            Numbers(UiLanguage.Resource("SequenceValue"), "ShaderVector", NodeInputs.Numbers(node).ToArray(), false);
            return;
        }
        foreach (var port in node.Ports.Where(p => !p.IsOutput && p.Widget != "hide"))
        {
            var title = PortLabel(node, port);
            var field = "ShaderPort_" + port.Id;
            var connected = wired.Contains(port.Id);
            if (port.Type is "Number" or "Vector2")
            {
                // Empty ports use per-pixel or per-vertex shader values. Even an explicit zero changes the output.
                var automatic = (node.Kind, port.Id) switch
                {
                    ("ShaderSample" or "ShaderVertex", "uv") => "nv_uv",
                    ("ShaderVertex", "position") => "nv_pos",
                    ("ShaderBufferRead", "index") => UiLanguage.Get("MaterialAutomatic"),
                    _ => null
                };
                Numbers(title, field, port.Type == "Number" ? [port] : NodeInputs.Components(node, port), connected, automatic);
            }
            else if (NodeInputs.SupportsChannels(node, port))
            {
                var current = NodeInputs.Channels(node, port);
                ShaderNumbers(title, field, NumericText(current), save, preview, values =>
                    NodeInputs.WithChannels(node, port.Id, GraphInputDefaults.Format(ShaderComponents(current, values))),
                    blocked: _ => connected);
            }
        }

        void Numbers(UiLabel title, string field, NodePort[] axes, bool connected, string? automatic = null)
        {
            var integer = (node.Kind, axes[0].Id) is ("ShaderVertex", "columns" or "rows") or ("ShaderComputeBuffer", "count");
            var text = axes.Select(p => automatic is null ? NodeInputs.Text(node, p.Id) : node.Settings.GetValueOrDefault(p.Id, "")).ToArray();
            ShaderNumbers(title, field, text, save, preview, values =>
            {
                var next = node;
                for (var i = 0; i < axes.Length; i++)
                {
                    if (text[i] == values[i])
                    {
                        continue;
                    }
                    var id = axes[i].Id;
                    var raw = values[i];
                    if (raw.Length > 0)
                    {
                        var number = ReadNumericProperty(raw, id, true);
                        if (integer && (number < 1 || number > int.MaxValue || number != Math.Truncate(number)))
                        {
                            throw new InvalidDataException(UiLanguage.Format("ShaderGraphDimension", id));
                        }
                        raw = number.ToString("R", CultureInfo.InvariantCulture);
                    }
                    next = NodeInputs.WithValue(next, id, raw);
                }
                return next;
            }, integer: integer, blocked: i => connected || wired.Contains(axes[i].Id),
                fallback: i => NumberFallback(node, axes[i].Id), automatic: automatic);
        }
    }

    private void ShaderNumbers(UiLabel title, string name, string[] values, Action<VisualNode> save,
        Action<VisualNode> preview, Func<string[], VisualNode> update, bool integer = false, bool rgba = false,
        Func<int, bool>? blocked = null, Func<int, double?>? fallback = null, string? automatic = null)
    {
        var labels = (rgba ? "RGBA" : "XYZW").Take(values.Length).Select(axis => axis.ToString()).ToArray();
        var boxes = values.Select((text, i) => new TextBox
        {
            Name = values.Length == 1 ? name : name + labels[i], MinWidth = 30, FontSize = 12, Padding = new(5, 3),
            IsEnabled = blocked?.Invoke(i) != true, Text = text
        }).ToArray();
        var step = integer ? 1 : .01;
        var vector = boxes.Length == 1 ? null : new VectorEditor(boxes, step, labels);
        var scalar = vector is null ? new NumericDragLabel(boxes[0], step) { IsEnabled = boxes[0].IsEnabled } : null;
        var apply = WorkbenchIcon.Button("Check", "Apply", Submit);
        apply.IsVisible = false;
        var tools = new Grid { ColumnDefinitions = new("*,Auto"), Children = { (Control?)vector ?? boxes[0], apply } };
        Grid.SetColumn(apply, 1);
        properties.Children.Add(new InspectorRow(title, tools, drag: scalar, vector: vector is not null, vectorWidth: boxes.Length));
        for (var index = 0; index < boxes.Length; index++)
        {
            var i = index;
            var box = boxes[i];
            if (!box.IsEnabled)
            {
                UiLanguage.Bind(box, TextBox.TextProperty, "GraphConnected");
                continue;
            }
            var drag = scalar ?? vector!.Labels[i];
            if (fallback is not null)
            {
                drag.Fallback = () => fallback(i);
                box.PlaceholderText = automatic is null ? fallback(i)?.ToString("R", CultureInfo.InvariantCulture)
                    : values.Length == 1 ? automatic : automatic + "." + "xy"[i];
            }
            drag.Culture = CultureInfo.InvariantCulture;
            if (integer)
            {
                drag.Minimum = 1;
                drag.Maximum = int.MaxValue;
            }
            drag.Started = BeginNumberDrag;
            string[] Dragged(double value)
            {
                var next = Read();
                next[i] = (integer ? Math.Round(value) : value).ToString("R", CultureInfo.InvariantCulture);
                return next;
            }
            drag.Preview = value =>
            {
                try
                {
                    preview(update(Dragged(value)));
                }
                catch (Exception error) when (error is ArgumentException or InvalidDataException or InvalidOperationException)
                {
                    // Other axes may still be incomplete. Report errors on commit.
                }
            };
            drag.Canceled = () => FinishNumberDrag(null);
            drag.Completed = value => FinishNumberDrag(() => save(update(Dragged(value))));
            box.TextChanged += (_, _) => apply.IsVisible = dragDocument is null && !Read().SequenceEqual(values);
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    Submit();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    box.Text = values[i];
                    e.Handled = true;
                }
            };
        }
        string[] Read() => boxes.Select((box, i) => box.IsEnabled ? box.Text?.Trim() ?? "" : values[i]).ToArray();
        void Submit() => _ = RunAsync(() =>
        {
            save(update(Read()));
            return Task.CompletedTask;
        });
    }
}
