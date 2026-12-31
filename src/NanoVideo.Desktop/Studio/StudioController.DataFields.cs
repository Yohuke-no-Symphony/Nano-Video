using System.Text.Json;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private void InspectAssetFields(Panel panel, Guid id, DataAssetSchema schema, JsonElement data, Action<JsonElement> save)
    {
        DataAssetFields fields;
        try
        {
            fields = new(id, schema, data);
        }
        catch (Exception error) when (error is InvalidDataException or InvalidOperationException or JsonException or
            KeyNotFoundException or FormatException or OverflowException)
        {
            panel.Children.Add(InspectorRow.Description(UiLanguage.Resource("ComponentSchemaChanged")));
            panel.Children.Add(InspectorRow.Description(error.Message));
            return;
        }
        var binding = fields.Binding;
        void Save(ScriptComponent next)
        {
            foreach (var (key, target) in next.Objects)
            {
                if (fields.Component.Objects.GetValueOrDefault(key) == target)
                {
                    continue;
                }
                var field = binding.Expanded.FirstOrDefault(port => port.Id == key);
                if (field is null || assets.Model.Describe(target) is not { } info || !AcceptsAssetField(field, info))
                {
                    throw new InvalidOperationException(UiLanguage.Get("InspectorResultInvalid"));
                }
            }
            save(fields.Write(next));
        }
        void Change(Func<ScriptComponent, ScriptComponent> update) => _ = RunAsync(() =>
        {
            Save(update(fields.Component));
            return Task.CompletedTask;
        });
        InspectBoundFields(panel, binding, fields.Component, [],
            (target, field, layout) => RenderScriptField(target, null, fields.Component, field, Change, layout, asset: true),
            (request, result) => Save(binding.Apply(fields.Component, request, result, Document)));
    }

    private bool AcceptsAssetField(ScriptPort field, AssetInfo item)
    {
        if (item.Missing)
        {
            return false;
        }
        const string PREFIX = "NanoVideo.Core.Assets.AssetRef<";
        if (field.ValueType is not { } value || !value.StartsWith(PREFIX, StringComparison.Ordinal))
        {
            return ComponentObjects.Accepts(field.ObjectKind, Document, item.Id);
        }
        var typeName = value[PREFIX.Length..^1];
        if (InspectorVersion?.AvailableEditors.DataAssets.Values.FirstOrDefault(type => type.TypeName == typeName)
            is { } schema)
        {
            return item.DataType == schema.Id;
        }
        var target = typeof(AssetInfo).Assembly.GetType(typeName);
        return target is not null && AssetReader.Supports(item, target);
    }

    private void DataFieldInput(Panel input, ScriptComponent component, ScriptPort field,
        Action<Func<ScriptComponent, ScriptComponent>> change)
    {
        Control control;
        if (field.Type == "Object")
        {
            var choices = AssetDatabase.DescribeAssets(Document).Where(item => AcceptsAssetField(field, item)).ToArray();
            var types = choices.Select(item => item.Type switch
            {
                NanoVideo.Core.Assets.AssetType.Resource => "File",
                NanoVideo.Core.Assets.AssetType.ShaderInclude => "Include",
                _ => item.Type.ToString()
            }).Distinct().ToArray();
            Guid? current = component.Objects.TryGetValue(field.Id, out var reference) ? reference : null;
            var picker = ReferencePicker(new(component.Id, field.Id, types, current, true),
                [(null, UiLanguage.Get("InspectorNoAsset")), .. choices.Select(item => ((Guid?)item.Id, item.Name))],
                current, "DataAssetReference", id => change(c => id.HasValue
                    ? c with { Objects = new(c.Objects) { [field.Id] = id.Value } } : ComponentValues.Reset(c, field)),
                thumbnail: field.Thumbnail);
            input.Children.Add(new InspectorRow(field.DisplayName, picker));
            control = picker;
        }
        else
        {
            var value = component.Parameters.GetValueOrDefault(field.Id, field.ComponentDefault!.Value);
            void Set(PropertyValue next) => change(c => c with { Parameters = new(c.Parameters) { [field.Id] = next } });
            if (field.Type == "Color")
            {
                byte Channel(int i) => (byte)Math.Clamp(Math.Round(value[i] * 255), 0, 255);
                var box = InspectorRow.ColorValue($"#{Channel(3):X2}{Channel(0):X2}{Channel(1):X2}{Channel(2):X2}");
                control = SequenceText(field.DisplayName, box.Text!, text =>
                {
                    var color = Color.Parse(text);
                    Set(new(color.R / 255d, color.G / 255d, color.B / 255d, color.A / 255d));
                }, input: box, panel: input);
            }
            else if (value.Count > 1)
            {
                control = SequenceChannels(field.DisplayName, value, Set, field.Id, panel: input, asset: true);
            }
            else if (field.ValueType == typeof(VideoTime).FullName)
            {
                control = AssetTime(input, field.DisplayName, value.X, v => Set(new(v)), field.Minimum, field.Maximum);
            }
            else
            {
                control = AssetNumber(input, field.DisplayName, value.X, v => Set(new(v)), field.ValueType == "int",
                    field.Minimum, field.Maximum);
            }
        }
        AutomationProperties.SetAutomationId(control, $"ComponentInput-{field.Id}");
    }

    private Grid AssetTime(Panel panel, UiLabel title, VideoTime value, Action<double> set, double? min = null, double? max = null) =>
        SequenceTime(title, value, set, panel: panel, min: min, max: max, asset: true);

    private Grid AssetNumber(Panel panel, UiLabel title, double value, Action<double> set, bool integer = false,
        double? min = null, double? max = null)
    {
        void Commit(double number)
        {
            if (!double.IsFinite(number) || number < min || number > max || integer && !double.IsInteger(number))
            {
                throw new InvalidOperationException(UiLanguage.Get("SequenceInvalidNumber"));
            }
            set(number);
        }
        var field = new TextBox { Text = value.ToString("R") };
        var drag = new NumericDragLabel(field, integer ? 1 : .01)
        {
            Minimum = min ?? double.MinValue, Maximum = max ?? double.MaxValue, SnapToStep = integer,
            Completed = number => SubmitValue(number.ToString("R"), _ => Commit(number))
        };
        return SequenceText(title, field.Text, text => Commit(ReadNumericProperty(text, title.Value, false)),
            input: field, panel: panel, drag: drag);
    }
}
