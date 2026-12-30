using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;

namespace NanoVideo.Desktop.Assets;

internal static class AssetSelectionInteraction
{
    internal static void Connect(Window window, AssetSelectionViewModel model, TextBox search,
        ListBox options, Button confirm, Button cancel)
    {
        window.DataContext = model;
        window.Opened += (_, _) =>
        {
            search.Focus();
            if (model.Selected is { IsAction: false } selected)
            {
                options.ScrollIntoView(selected);
            }
            else if (options.ItemCount > 0)
            {
                // A clear action may be last in a long list. Open at the first actual choice.
                options.ScrollIntoView(0);
            }
        };
        window.AddHandler(InputElement.KeyDownEvent, Navigate, RoutingStrategies.Tunnel);
        confirm.Click += (_, _) => Choose();
        cancel.Click += (_, _) => window.Close(null);
        options.DoubleTapped += (_, e) =>
        {
            if ((e.Source as Control)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is AssetChoice item &&
                item == model.Selected)
            {
                Choose();
                e.Handled = true;
            }
        };

        void Choose()
        {
            if (model.CanChoose)
            {
                window.Close(model.Selected);
            }
        }

        void Navigate(object? sender, KeyEventArgs e)
        {
            if (e.Source is ComboBox || (e.Source as Control)?.FindAncestorOfType<ComboBox>() is not null)
            {
                return;
            }
            if (e.Key == Key.Escape)
            {
                window.Close(null);
            }
            else if (e.Key == Key.Enter && e.Source is not Button)
            {
                Choose();
            }
            else if (search.IsFocused && e.Key is Key.Up or Key.Down && options.ItemCount > 0)
            {
                options.SelectedIndex = Math.Clamp(options.SelectedIndex + (e.Key == Key.Up ? -1 : 1), 0, options.ItemCount - 1);
                options.ScrollIntoView(options.SelectedIndex);
            }
            else
            {
                return;
            }
            e.Handled = true;
        }
    }
}
