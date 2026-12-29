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
        if (instance && !modified && (property.Type == "SamplerState" || property.Widget is "gradient" or "curve"))
        {
            Content = Editor;
            return;
        }
        var detail = instance ? "MaterialFollow" : "MaterialDefault";
        var button = WorkbenchIcon.Button("Refresh", detail, reset);
        button.Name = "MaterialReset";
        button.Tag = property.Name;
        button.Width = 24;
        button.VerticalAlignment = VerticalAlignment.Top;
        button.IsEnabled = modified;
        UiLanguage.Bind(button, AutomationProperties.NameProperty, () => $"{property.Title} · {UiLanguage.Get(detail)}");
        UiLanguage.Bind(button, ToolTip.TipProperty, () => instance
            ? $"{UiLanguage.Get(detail)}\n{UiLanguage.Get("MaterialKeepKeys")}" : UiLanguage.Get(detail));
        Grid.SetColumn(button, 1);
        Content = new Grid { ColumnDefinitions = new("*,Auto"), ColumnSpacing = 2, Children = { Editor, button } };
    }

    public StackPanel Editor { get; } = new() { Spacing = 5 };
}
