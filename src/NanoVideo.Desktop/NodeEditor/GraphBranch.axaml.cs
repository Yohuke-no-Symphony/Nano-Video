using Avalonia.Controls;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed partial class GraphBranch : UserControl
{
    public GraphBranch(Button link)
    {
        InitializeComponent();
        TitleBar.Children.Add(link);
        ExpandButton.Click += (_, _) => Toggle();
    }

    internal StackPanel Children => Items;
    internal event Action? Expanding;

    internal void Toggle()
    {
        if (!Items.IsVisible)
        {
            Expanding?.Invoke();
        }
        Items.IsVisible = !Items.IsVisible;
        Arrow.Kind = Items.IsVisible ? "ChevronDown" : "ChevronRight";
    }
}
