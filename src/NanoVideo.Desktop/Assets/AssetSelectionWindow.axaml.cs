using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal sealed partial class AssetSelectionWindow : Window
{
    private readonly AssetSelectionViewModel model;

    internal AssetSelectionWindow(AssetSelectionViewModel model)
    {
        InitializeComponent();
        WindowHeader.Attach(this);
        DataContext = this.model = model;
        Opened += (_, _) =>
        {
            Search.Focus();
            if (model.Selected is { } choice)
            {
                Options.ScrollIntoView(choice);
            }
        };
        AddHandler(KeyDownEvent, Navigate, RoutingStrategies.Tunnel);
    }

    private void Navigate(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close(null);
        }
        else if (e.Key == Key.Enter && e.Source is not Button)
        {
            Choose(sender, e);
        }
        else if (Search.IsFocused && e.Key is Key.Up or Key.Down && Options.ItemCount > 0)
        {
            Options.SelectedIndex = Math.Clamp(Options.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, Options.ItemCount - 1);
            Options.ScrollIntoView(Options.SelectedIndex);
        }
        else
        {
            return;
        }
        e.Handled = true;
    }

    private void ChooseItem(object? sender, TappedEventArgs e)
    {
        if ((e.Source as Control)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is AssetChoice { Available: true } choice)
        {
            Close(choice);
            e.Handled = true;
        }
    }

    private void Choose(object? sender, RoutedEventArgs e)
    {
        if (model.CanChoose)
        {
            Close(model.Selected);
        }
    }

    private void Cancel(object? sender, RoutedEventArgs e) => Close(null);
}
