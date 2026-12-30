using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class InspectorSection : UserControl
{
    public InspectorSection(UiLabel title, Control body, UiLabel? summary = null, bool expanded = false,
        Control? action = null)
    {
        InitializeComponent();
        title.Bind(Caption, TextBlock.TextProperty);
        title.Bind(InspectorSectionToggle, AutomationProperties.NameProperty);
        summary?.Bind(InspectorSectionSummary, TextBlock.TextProperty);
        InspectorSectionSummary.IsVisible = summary.HasValue;
        if (action is not null)
        {
            Grid.SetColumn(action, 1);
            Header.Children.Add(action);
            Grid.SetColumn(InspectorSectionSummary, 1);
            Grid.SetRow(InspectorSectionSummary, 1);
            InspectorSectionSummary.FontSize = 11;
            title.Bind(Caption, ToolTip.TipProperty);
            summary?.Bind(InspectorSectionSummary, ToolTip.TipProperty);
        }
        Body.Content = body;
        InspectorSectionToggle.IsCheckedChanged += (_, _) =>
        {
            Refresh();
            ExpansionChanged?.Invoke(IsExpanded);
        };
        InspectorSectionToggle.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right)
            {
                IsExpanded = e.Key == Key.Right;
                e.Handled = true;
            }
        };
        IsExpanded = expanded;
        Refresh();
    }

    public bool IsExpanded
    {
        get => InspectorSectionToggle.IsChecked == true;
        set => InspectorSectionToggle.IsChecked = value;
    }

    public event Action<bool>? ExpansionChanged;

    private void Refresh()
    {
        Arrow.RenderTransform = new RotateTransform(IsExpanded ? 90 : 0);
        Body.IsVisible = IsExpanded;
    }
}
