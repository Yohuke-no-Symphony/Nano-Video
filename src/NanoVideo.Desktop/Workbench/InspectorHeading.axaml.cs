using Avalonia.Controls;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class InspectorHeading : UserControl
{
    internal InspectorHeading(string icon, UiLabel title, Control? action, bool first)
    {
        InitializeComponent();
        Icon.Kind = icon;
        title.Bind(Caption, TextBlock.TextProperty);
        ActionHost.Content = action;
        BorderThickness = new(0, first ? 0 : 1, 0, 0);
    }
}
