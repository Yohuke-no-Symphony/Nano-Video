using Avalonia.Automation;
using Avalonia.Controls;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Rendering;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class MaterialParameterRow : UserControl
{
    public MaterialParameterRow(ShaderProperty property, bool instance, bool modified, Action reset)
    {
        InitializeComponent();
        var detail = instance ? "MaterialFollow" : "MaterialDefault";
        MaterialReset.Command = new RelayCommand(reset);
        MaterialReset.Tag = property.Name;
        MaterialReset.IsEnabled = modified;
        UiLanguage.Bind(MaterialReset, AutomationProperties.NameProperty, () => $"{property.Title} · {UiLanguage.Get(detail)}");
        UiLanguage.Bind(MaterialReset, ToolTip.TipProperty, () => instance && property.IsNumeric
            ? $"{UiLanguage.Get(detail)}\n{UiLanguage.Get("MaterialKeepKeys")}" : UiLanguage.Get(detail));
        if (instance && property.Type == "Texture2D" && property.Widget is "gradient" or "curve")
        {
            LayoutGrid.Children.Remove(Editor);
            LayoutGrid.Children.Insert(0, new InspectorSection(property.Title, Editor, expanded: modified)
            {
                Name = "MaterialTable", Tag = property.Name
            });
        }
    }

    public StackPanel Editor => ParameterEditor;
    public Grid Actions => ParameterActions;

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
