using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Editors;

// Project markup is data. Never pass it to a CLR/XAML type resolver or allow it to construct bindings.
internal sealed partial class EditorTemplate(ProjectResource[] resources)
{
    private const string AVALONIA = "https://github.com/avaloniaui";
    private const string XAML = "http://schemas.microsoft.com/winfx/2006/xaml";
    private readonly HashSet<Guid> pending = [];
    private readonly Dictionary<string, (Control Control, string Location)> bindings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (StackPanel Control, string Location)> fields = new(StringComparer.Ordinal);
    private readonly Dictionary<string, WrapPanel> toolbars = new(StringComparer.Ordinal);
    private readonly List<ProjectResource> dependencies = [];

    public IEnumerable<string> Fields => fields.Keys;
    internal IEnumerable<string> Bindings => bindings.Keys;
    internal bool Matches(ProjectResource[] current) => dependencies.All(resource => current.Contains(resource));

    public Control Load(string owner, string source) =>
        Read(owner, source, (path, root) => Build(path, root));

    public Panel Field(string key) => fields[key].Control;

    public WrapPanel? ToolBar(string key) => toolbars.GetValueOrDefault(key);

    public Control? Find(string key) => bindings.GetValueOrDefault(key).Control;

    public void Validate(Func<string, bool> usableField, Func<string, Control, bool> compatible)
    {
        foreach (var (key, (_, location)) in fields)
        {
            if (!usableField(key))
            {
                throw new InvalidDataException($"{location} {key}");
            }
        }
        foreach (var (key, (control, location)) in bindings)
        {
            if (!compatible(key, control))
            {
                throw new InvalidDataException($"{location} {key}");
            }
        }
    }

    private T Read<T>(string owner, string source, Func<string, XElement, T> parse)
    {
        var resource = EditorViews.Resolve(resources, owner, source);
        if (!pending.Add(resource.Id))
        {
            throw new InvalidDataException($"{owner} → {resource.Path} → …");
        }
        dependencies.Add(resource);
        try
        {
            return parse(resource.Path, EditorViews.Parse(resource));
        }
        finally
        {
            pending.Remove(resource.Id);
        }
    }

    private static string Location(string path, XObject node)
    {
        var info = (IXmlLineInfo)node;
        return $"{path} ({info.LineNumber},{info.LinePosition})";
    }

    private static InvalidDataException Invalid(string path, XObject node, string? detail = null) =>
        new($"{Location(path, node)} {UiLanguage.Get("EditorViewInvalid")} {detail ?? (node as XElement)?.Name.LocalName ?? node.ToString()}");

    private static void Check(string path, XElement node, params string[] names)
    {
        if (node.Name.NamespaceName is not (AVALONIA or "using:NanoVideo" or ""))
        {
            throw Invalid(path, node);
        }
        foreach (var attribute in node.Attributes().Where(a => !a.IsNamespaceDeclaration))
        {
            if (!names.Contains(attribute.Name.LocalName) || attribute.Name.NamespaceName.Length != 0 &&
                !(attribute.Name.NamespaceName == XAML && attribute.Name.LocalName is "Key" or "Name"))
            {
                throw Invalid(path, attribute);
            }
        }
    }

    internal static Control Create(string kind) => kind switch
    {
        "UserControl" => new UserControl(),
        "StackPanel" or "Column" => new StackPanel(),
        "Row" => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 },
        "ToolBar" => new WrapPanel { ItemSpacing = 4, LineSpacing = 2 },
        "Grid" => new Grid(),
        "DockPanel" => new DockPanel(),
        "Border" => new Border(),
        "ScrollViewer" => new ScrollViewer(),
        "TextBlock" => new TextBlock(),
        "TextBox" => new TextBox(),
        "Button" => new Button(),
        "NumericUpDown" => new NumericUpDown(),
        "ScalarEditor" => new ScalarEditor(),
        "ReorderList" => new ReorderList(),
        "CheckBox" => new CheckBox(),
        "ListBox" => new ListBox { Classes = { "editorList" } },
        "TreeView" => new TreeView(),
        "Canvas" => new EditorDrawingSurface(),
        "WorkbenchIcon" => new WorkbenchIcon(),
        "InspectorSection" => new InspectorSection(),
        "InspectorRow" => new InspectorRow(),
        "VectorEditor" => new VectorEditor(),
        "PropertyField" => new StackPanel(),
        _ => throw new ArgumentException(kind)
    };

    private Control Build(string path, XElement node)
    {
        var name = node.Name.LocalName;
        if (name == "Include")
        {
            Check(path, node, "Source");
            try
            {
                return Load(path, node.Attribute("Source")?.Value ?? "");
            }
            catch (InvalidDataException error)
            {
                throw Invalid(path, node, error.Message);
            }
        }
        if (node.Name.NamespaceName is not (AVALONIA or "using:NanoVideo" or ""))
        {
            throw Invalid(path, node);
        }
        Control control;
        try
        {
            control = Create(name);
        }
        catch (ArgumentException)
        {
            throw Invalid(path, node);
        }
        var key = (string?)null;
        var slot = name == "PropertyField";
        foreach (var attribute in node.Attributes().Where(a => !a.IsNamespaceDeclaration))
        {
            var property = attribute.Name.LocalName;
            var value = attribute.Value;
            if (attribute.Name.NamespaceName.Length > 0 && !(attribute.Name.NamespaceName == XAML && property == "Name"))
            {
                throw Invalid(path, attribute);
            }
            try
            {
                if (property == "Name")
                {
                    control.Name = value;
                }
                else if (property == "Key" && slot)
                {
                    key = value;
                }
                else if (value.StartsWith("{Binding ", StringComparison.Ordinal) && value.EndsWith('}') &&
                    (control, property) is (Button, "Command") or (TextBox or TextBlock, "Text") or
                        (NumericUpDown or ScalarEditor, "Value") or (CheckBox, "IsChecked") or (ListBox or TreeView, "ItemsSource"))
                {
                    if (key is not null)
                    {
                        throw Invalid(path, attribute);
                    }
                    key = value[9..^1].Trim();
                    if (key.Length == 0 || key.Any(c => !(char.IsLetterOrDigit(c) || c is '_' or '-')))
                    {
                        throw Invalid(path, attribute);
                    }
                }
                else if (!Set(control, property, value))
                {
                    throw Invalid(path, attribute);
                }
            }
            catch (Exception error) when (error is ArgumentException or FormatException or InvalidOperationException or OverflowException)
            {
                throw Invalid(path, attribute);
            }
        }
        key ??= control.Name;
        if (slot && (string.IsNullOrWhiteSpace(key) || !fields.TryAdd(key, ((StackPanel)control, Location(path, node)))))
        {
            throw Invalid(path, node, key);
        }
        if (slot)
        {
            control.Name ??= key;
        }
        if (key is not null && !slot && control is Button or TextBox or TextBlock or NumericUpDown or ScalarEditor or CheckBox or ListBox or TreeView or EditorDrawingSurface or VectorEditor &&
            !bindings.TryAdd(key, (control, Location(path, node))))
        {
            throw Invalid(path, node, key);
        }
        if (control is WrapPanel toolbar && key is not null && !toolbars.TryAdd(key, toolbar))
        {
            throw Invalid(path, node, key);
        }
        if (control is ScalarEditor scalar && scalar.Minimum > scalar.Maximum)
        {
            throw Invalid(path, node);
        }
        foreach (var child in node.Elements())
        {
            if (child.Name.LocalName == name + ".Styles" || child.Name.LocalName == name + ".Resources")
            {
                Styles(path, child, control);
                continue;
            }
            var nested = Build(path, child);
            switch (control)
            {
                case Panel panel when !slot && control is not (ScalarEditor or VectorEditor):
                    panel.Children.Add(nested);
                    break;
                case Border { Child: null } border:
                    border.Child = nested;
                    break;
                case InspectorRow { Editor: null } row:
                    row.Editor = nested;
                    break;
                case InspectorSection { Body: null } section:
                    section.Body = nested;
                    break;
                case ContentControl { Content: null } content:
                    content.Content = nested;
                    break;
                default:
                    throw Invalid(path, child);
            }
        }
        return control;
    }

    internal static void SetButtonLabel(Button button, string? label)
    {
        if (button.Content is WorkbenchIcon)
        {
            ToolTip.SetTip(button, label);
            AutomationProperties.SetName(button, label ?? "");
        }
        else
        {
            button.Content = label;
        }
    }

    private static bool Set(Control control, string name, string value)
    {
        switch (control, name)
        {
            case (_, "Classes"):
                foreach (var item in value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    control.Classes.Add(item);
                }
                break;
            case (_, "Grid.Row"):
                Grid.SetRow(control, int.Parse(value, CultureInfo.InvariantCulture));
                break;
            case (_, "Grid.Column"):
                Grid.SetColumn(control, int.Parse(value, CultureInfo.InvariantCulture));
                break;
            case (_, "Grid.ColumnSpan"):
                Grid.SetColumnSpan(control, int.Parse(value, CultureInfo.InvariantCulture));
                break;
            case (_, "Grid.RowSpan"):
                Grid.SetRowSpan(control, int.Parse(value, CultureInfo.InvariantCulture));
                break;
            case (_, "DockPanel.Dock"):
                DockPanel.SetDock(control, Enum.Parse<Avalonia.Controls.Dock>(value));
                break;
            case (ScalarEditor, "ColumnDefinitions" or "RowDefinitions" or "RowSpacing" or "ColumnSpacing"):
                throw new ArgumentException(name);
            case (Grid grid, "ColumnDefinitions"):
                grid.ColumnDefinitions = new(value);
                break;
            case (Grid grid, "RowDefinitions"):
                grid.RowDefinitions = new(value);
                break;
            case (Grid grid, "RowSpacing"):
                grid.RowSpacing = double.Parse(value, CultureInfo.InvariantCulture);
                break;
            case (Grid grid, "ColumnSpacing"):
                grid.ColumnSpacing = double.Parse(value, CultureInfo.InvariantCulture);
                break;
            case (WrapPanel toolbar, "Orientation"):
                toolbar.Orientation = Enum.Parse<Orientation>(value);
                break;
            case (StackPanel stack, "Orientation"):
                stack.Orientation = Enum.Parse<Orientation>(value);
                break;
            case (VectorEditor vector, "Compact"):
                vector.Compact = bool.Parse(value);
                break;
            case (VectorEditor vector, "Step"):
                vector.Step = double.Parse(value, CultureInfo.InvariantCulture);
                break;
            case (TextBlock text, "Text"):
                text.Text = value;
                break;
            case (TextBlock text, "TextWrapping"):
                text.TextWrapping = Enum.Parse<TextWrapping>(value);
                break;
            case (TextBox input, "Watermark" or "PlaceholderText"):
                input.PlaceholderText = value;
                break;
            case (Button button, "Icon") when button is not CheckBox:
                ArgumentException.ThrowIfNullOrWhiteSpace(value);
                button.Content = new WorkbenchIcon { Kind = value, Width = 16, Height = 16 };
                button.Classes.Add("tool");
                break;
            case (Button button, "Content"):
                button.Content = value;
                break;
            case (WorkbenchIcon icon, "Kind"):
                icon.Kind = value;
                break;
            case (InspectorRow row, "Title"):
                row.Title = value;
                break;
            case (InspectorSection section, "Title"):
                section.Title = value;
                break;
            default:
                var (property, parsed) = Property(control, name, value);
                if (parsed is Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension resource)
                {
                    control.Bind(property, resource);
                }
                else
                {
                    control.SetValue(property, parsed);
                }
                break;
        }
        return true;
    }
}
