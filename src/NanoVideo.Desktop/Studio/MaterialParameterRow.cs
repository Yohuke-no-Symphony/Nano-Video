using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Studio;

internal sealed class MaterialParameterRow : UserControl
{
    public MaterialParameterRow(ShaderProperty property, bool instance, bool modified, Action reset)
    {
        var detail = instance ? "MaterialFollow" : "MaterialDefault";
        var button = WorkbenchIcon.Button("Refresh", detail, reset);
        button.Name = "MaterialReset";
        button.Tag = property.Name;
        button.Width = 24;
        button.VerticalAlignment = VerticalAlignment.Top;
        button.IsEnabled = modified;
        UiLanguage.Bind(button, AutomationProperties.NameProperty, () => $"{property.Title} · {UiLanguage.Get(detail)}");
        UiLanguage.Bind(button, ToolTip.TipProperty, () => instance && property.IsNumeric
            ? $"{UiLanguage.Get(detail)}\n{UiLanguage.Get("MaterialKeepKeys")}" : UiLanguage.Get(detail));
        Actions.Children.Add(button);
        Grid.SetColumn(Actions, 1);
        Control body = Editor;
        if (instance && property.Type == "Texture2D" && property.Widget is "gradient" or "curve")
        {
            body = new InspectorSection(property.Title, Editor, expanded: modified)
            {
                Name = "MaterialTable", Tag = property.Name
            };
        }
        Content = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 2, Children = { body, Actions } };
    }

    public StackPanel Editor { get; } = new() { Spacing = 5 };
    public Grid Actions { get; } = new() { ColumnDefinitions = new("Auto"), VerticalAlignment = VerticalAlignment.Top };

    internal void AlignActions()
    {
        if (Content is Grid layout && layout.Children[0] == Editor &&
            Editor.Children.FirstOrDefault() is InspectorRow first)
        {
            layout.Children.Clear();
            Content = Editor;
            first.AddAction(Actions);
        }
    }
}
