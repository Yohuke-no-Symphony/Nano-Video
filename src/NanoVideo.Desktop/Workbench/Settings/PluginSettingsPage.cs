using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia.Controls;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Extensions;
using NanoVideo.Desktop.Studio;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Workbench;

internal sealed class PluginSettingsPage : IDisposable
{
    private readonly object draft;
    private readonly JsonElement initial;
    private readonly List<Control> editors = [];
    private readonly List<Func<bool>> checks = [];
    private readonly List<(string Name, Control Target)> fields = [];

    public PluginSettingsPage(Type type, string id, string path, string[] keywords, SettingsValues values,
        IReadOnlyList<Type> controls, StudioController studio)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        TypeName = type.FullName;
        Id = id;
        Path = path;
        Keywords = string.Join(" ", keywords);
        draft = values.Pages.TryGetValue(id, out var data)
            ? DataAssetJson.Deserialize(data, type)
            : Activator.CreateInstance(type) ?? throw new InvalidDataException(type.FullName);
        initial = DataAssetJson.Serialize(draft);
        var body = new StackPanel { Margin = new(22, 18), Spacing = 10 };
        Tab = new() { Header = path, Content = new ScrollViewer { Content = body } };
        body.Children.Add(new ContentControl { Classes = { "section" }, Content = path.Split('/')[^1] });

        var custom = controls.SelectMany(control => control.GetCustomAttributes<SettingsEditorAttribute>()
            .Where(attribute => attribute.SettingsType == type)
            .Select(attribute => (Field: attribute.Field ?? "", Control: control)))
            .ToDictionary(pair => pair.Field, pair => pair.Control);
        if (custom.TryGetValue("", out var page))
        {
            body.Children.Add(CreateEditor(page));
            return;
        }
        foreach (var (property, input) in type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Select(property => (property, property.GetCustomAttribute<InputAttribute>()))
            .Where(pair => pair.Item2 is not null).OrderBy(pair => pair.Item2!.Order))
        {
            var field = input!;
            if (!property.CanRead || !property.CanWrite || property.GetIndexParameters().Length != 0)
            {
                throw new InvalidDataException(property.Name);
            }
            var editor = custom.TryGetValue(field.Id, out var control)
                ? CreateEditor(control) : CreateInput(property, field, studio);
            fields.Add((field.Name, editor));
            body.Children.Add(new InspectorRow(field.Name, editor));
        }
    }

    public string? TypeName { get; }
    public string Id { get; }
    public string Path { get; }
    public string Keywords { get; }
    public TabItem Tab { get; }
    public IReadOnlyList<(string Name, Control Target)> Fields => fields;

    private Control CreateEditor(Type type)
    {
        var control = (Control)Activator.CreateInstance(type)!;
        control.DataContext = draft;
        editors.Add(control);
        return control;
    }

    private Control CreateInput(PropertyInfo property, InputAttribute input, StudioController studio)
    {
        var type = property.PropertyType;
        var value = property.GetValue(draft);
        void Set(object? next) => property.SetValue(draft, next);
        if (type == typeof(bool))
        {
            var toggle = new CheckBox { IsChecked = (bool?)value };
            toggle.IsCheckedChanged += (_, _) => Set(toggle.IsChecked == true);
            return toggle;
        }
        if (type.IsEnum)
        {
            var options = new ComboBox { ItemsSource = Enum.GetValues(type), SelectedItem = value };
            options.SelectionChanged += (_, _) => Set(options.SelectedItem);
            return options;
        }
        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(AssetRef<>))
        {
            var id = (Guid)type.GetProperty("Id")!.GetValue(value)!;
            return studio.SettingsReference(type.GenericTypeArguments[0], input, id,
                next => Set(Activator.CreateInstance(type, next ?? Guid.Empty)));
        }
        if (type == typeof(string))
        {
            var text = new TextBox { Text = (string?)value };
            text.TextChanged += (_, _) => Set(text.Text ?? "");
            return text;
        }
        if (type == typeof(int) || type == typeof(double) || type == typeof(float))
        {
            var number = new NumericUpDown
            {
                Minimum = type == typeof(int) ? int.MinValue : decimal.MinValue,
                Maximum = type == typeof(int) ? int.MaxValue : decimal.MaxValue,
                FormatString = type == typeof(int) ? "0" : "G",
                Value = Convert.ToDecimal(value),
                Increment = type == typeof(int) ? 1 : .1m
            };
            bool Valid() => number.Value is { } n && (type != typeof(int) || n == decimal.Truncate(n));
            number.ValueChanged += (_, _) =>
            {
                if (Valid())
                {
                    Set(Convert.ChangeType(number.Value, type));
                }
            };
            checks.Add(Valid);
            return number;
        }

        // Complex data shares the stable field names and enum serialization used by .nvasset files.
        var json = new TextBox { Text = value is null ? "null" : DataAssetJson.Serialize(value).GetRawText() };
        bool ReadJson()
        {
            try
            {
                using var document = JsonDocument.Parse(json.Text ?? "");
                Set(document.RootElement.ValueKind == JsonValueKind.Null && !type.IsValueType
                    ? null : DataAssetJson.Deserialize(document.RootElement, type));
                return true;
            }
            catch (JsonException)
            {
                return false;
            }
        }
        checks.Add(ReadJson);
        return json;
    }

    public SettingsValues Apply(SettingsValues current)
    {
        if (checks.Any(check => !check()))
        {
            throw new InvalidDataException(Path + " · " + UiLanguage.Get("ComponentSchemaChanged"));
        }
        var changed = DataAssetJson.Serialize(draft);
        if (JsonElement.DeepEquals(initial, changed))
        {
            return current;
        }
        if (!current.Pages.TryGetValue(Id, out var existing))
        {
            return current.Set(Id, changed);
        }
        var result = JsonObject.Create(existing)!;
        foreach (var field in changed.EnumerateObject())
        {
            if (!initial.TryGetProperty(field.Name, out var old) || !JsonElement.DeepEquals(old, field.Value))
            {
                result[field.Name] = JsonNode.Parse(field.Value.GetRawText());
            }
        }
        return current.Set(Id, JsonSerializer.SerializeToElement(result));
    }

    public void Dispose()
    {
        foreach (var disposable in editors.OfType<IDisposable>())
        {
            try
            {
                disposable.Dispose();
            }
            catch (Exception error)
            {
                System.Diagnostics.Trace.TraceWarning(error.Message);
            }
        }
    }
}
