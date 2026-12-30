using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private Func<VisualNode, VisualNode>? ShaderNodeFields(VisualNode node)
    {
        var fields = new Dictionary<string, TextBox>();
        TextBox Field(string key, string? value = null)
        {
            var box = new TextBox
            {
                Name = "ShaderField" + key, Text = value ?? node.Settings.GetValueOrDefault(key, "")
            };
            properties.Children.Add(new InspectorRow(UiLanguage.Resource("ShaderField" + key), box));
            fields.Add(key, box);
            return box;
        }
        ScriptAsset[]? functions = null;
        ComboBox? choice = null;
        switch (node.Kind)
        {
            case "GraphInput":
                if (editor.Canvas.Mode == GraphKind.Shader)
                {
                    Field("Name").PlaceholderText = ShaderGraphs.UniformName(node);
                }
                Field("Group");
                Field("Widget");
                var port = node.Ports[0];
                if (port.Type is "Vector3" or "Vector4")
                {
                    Field("Default").PlaceholderText = port.Type == "Vector3" ? "0,0,0" : "0,0,0,1";
                }
                if (port.Type == "Number")
                {
                    Field("Min", port.Minimum?.ToString("R", CultureInfo.InvariantCulture));
                    Field("Max", port.Maximum?.ToString("R", CultureInfo.InvariantCulture));
                }
                break;
            case "ShaderCompute":
            case "ShaderComputeBuffer":
                Field("Resource").PlaceholderText = $"nv_state_{node.Id:N}";
                break;
            case "ShaderHistory":
            case "ShaderBufferHistory":
                var matching = node.Kind == "ShaderHistory" ? "ShaderCompute" : "ShaderComputeBuffer";
                var resources = GraphData.Nodes.Where(n => n.Kind == matching)
                    .Select(n => n.Settings.GetValueOrDefault("Resource", $"nv_state_{n.Id:N}")).ToList();
                var current = node.Settings.GetValueOrDefault("Resource");
                if (current is not null && !resources.Contains(current))
                {
                    resources.Add(current);
                }
                resources.Insert(0, UiLanguage.Get("MaterialAutomatic"));
                var resource = new ComboBox
                {
                    Name = "ShaderHistorySource", ItemsSource = resources,
                    HorizontalAlignment = HorizontalAlignment.Stretch, SelectedIndex = current is null ? 0 : resources.IndexOf(current)
                };
                properties.Children.Add(new InspectorRow(UiLanguage.Resource("ShaderFieldResource"), resource));
                return updated =>
                {
                    var values = new Dictionary<string, string>(updated.Settings);
                    if (resource.SelectedIndex > 0)
                    {
                        values["Resource"] = resources[resource.SelectedIndex];
                    }
                    else
                    {
                        values.Remove("Resource");
                    }
                    return updated with { Settings = values };
                };
            case "ShaderSample":
                Field("Sampler").PlaceholderText = "linearSampler";
                break;
            case "ShaderFunction":
                functions = Document.Scripts.Where(s => s.Kind == "Shader" && !s.Missing).ToArray();
                choice = new ComboBox
                {
                    Name = "ShaderFunctionSource", HorizontalAlignment = HorizontalAlignment.Stretch,
                    ItemsSource = functions.Select(s => s.Path ?? s.Label).Prepend(UiLanguage.Get("ShaderInlineSource")).ToArray(),
                    SelectedIndex = node.ScriptId is null ? 0 : Array.FindIndex(functions, s => s.Id == node.ScriptId) + 1
                };
                properties.Children.Add(new InspectorRow(UiLanguage.Resource("ProjectShader"), choice));
                Field("Function");
                var source = Field("Source", node.Source);
                source.AcceptsReturn = true;
                source.MinHeight = 80;
                source.MaxHeight = 280;
                void Refresh() => source.IsVisible = choice.SelectedIndex == 0;
                choice.SelectionChanged += (_, _) => Refresh();
                Refresh();
                break;
            default:
                return null;
        }
        return Apply;

        VisualNode Apply(VisualNode updated)
        {
            if (choice is not null)
            {
                var script = choice.SelectedIndex > 0 ? functions![choice.SelectedIndex - 1] : null;
                var code = script is null ? fields["Source"].Text ?? "" :
                    ShaderIncludes.Expand(Document.Resources, script.Path ?? "", script.Source);
                return ShaderGraphs.Function(updated with { ScriptId = script?.Id }, code, fields["Function"].Text?.Trim() ?? "");
            }
            var options = new Dictionary<string, string>(updated.Settings);
            foreach (var (key, field) in fields)
            {
                if (key is "Min" or "Max")
                {
                    continue;
                }
                var text = field.Text?.Trim();
                if (string.IsNullOrEmpty(text) || key == "Default" && node.Ports[0].Type != updated.Ports[0].Type)
                {
                    options.Remove(key);
                }
                else
                {
                    options[key] = text;
                }
            }
            updated = updated with { Settings = options };
            if (node.Kind == "GraphInput" && updated.Ports[0].Type == "Number")
            {
                double? Bound(string key) => fields.TryGetValue(key, out var field) && !string.IsNullOrWhiteSpace(field.Text)
                    ? ReadNumericProperty(field.Text, UiLanguage.Get("ShaderField" + key), true) : null;
                var minimum = Bound("Min");
                var maximum = Bound("Max");
                if (minimum > maximum)
                {
                    throw new InvalidDataException(UiLanguage.Get("PortInvalidDefault"));
                }
                updated = updated with { Ports = [updated.Ports[0] with { Minimum = minimum, Maximum = maximum }] };
            }
            if (node.Kind == "GraphInput" && updated.Ports[0].Type is "Vector3" or "Vector4" &&
                !GraphInputDefaults.TryGet(updated, out _))
            {
                throw new InvalidDataException(UiLanguage.Get("PortInvalidDefault"));
            }
            return updated;
        }
    }

    private void InspectShaderVector(Track track, Clip? clip, GraphAsset graph, VisualNode input,
        EffectInstance effect, PropertyValue initial)
    {
        var key = input.Id.ToString("N");
        var value = effect.ExtendedParameters?.GetValueOrDefault(key, initial) ?? initial;
        var title = input.Label;
        void Set(PropertyValue next) => SequenceEditor.Commit(s =>
            TimelineProperties.ChangeEffect(s, effect.Id, e => EffectInputs.SetValue(graph, e, input.Id, next)));
        Grid field;
        if (value.Count == 4 && input.Settings.GetValueOrDefault("Widget", "color") == "color")
        {
            byte Byte(double component) => (byte)Math.Clamp(Math.Round(component * 255), 0, 255);
            var box = InspectorRow.ColorValue($"#{Byte(value.W):X2}{Byte(value.X):X2}{Byte(value.Y):X2}{Byte(value.Z):X2}");
            box.Name = "ShaderInstanceColor";
            field = SequenceText(title, box.Text!, text =>
            {
                var color = Color.Parse(text);
                Set(new(color.R / 255d, color.G / 255d, color.B / 255d, color.A / 255d));
            }, input: box, panel: effects);
        }
        else
        {
            Grid Axis(int index) => SequenceNumber($"{title} · {"XYZW"[index]}", value[index], next =>
            {
                var values = value.ToFloats();
                values[index] = (float)next;
                Set(PropertyValue.From(values));
            }, panel: effects);
            field = Axis(0);
            for (var i = 1; i < value.Count; i++)
            {
                Axis(i);
            }
        }
        AttachDrivers(new(track, 0, 0, false, clip, effect, key, title), title, field, effects, value);
        var reset = WorkbenchIcon.Button("Refresh", "EffectInputResetAll", () => SequenceEditor.ResetInput(effect.Id, input.Id));
        reset.IsEnabled = effect.OverridesInput(input.Id);
        Grid.SetColumn(reset, field.ColumnDefinitions.Count);
        field.ColumnDefinitions.Add(new(GridLength.Auto));
        field.Children.Add(reset);
    }
}
