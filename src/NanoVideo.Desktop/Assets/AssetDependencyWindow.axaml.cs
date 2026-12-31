using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace NanoVideo.Desktop.Assets;

internal sealed partial class AssetDependencyWindow : UserControl
{
    public AssetDependencyWindow()
    {
        InitializeComponent();
        RelatedAssets.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnTapped(object? sender, TappedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is AssetDependencyItem item)
        {
            e.Handled = true;
            ((AssetDependencyViewModel)DataContext!).Locate(item);
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && RelatedAssets.SelectedItem is AssetDependencyItem item)
        {
            e.Handled = true;
            ((AssetDependencyViewModel)DataContext!).Locate(item);
        }
    }
}
