using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;

namespace NanoVideo.Desktop.Diagnostics;

internal sealed partial class ConsoleView : UserControl
{
    public ConsoleView()
    {
        InitializeComponent();
        DataContext = Model;
        SizeChanged += (_, _) => SizeDetails();
        Toolbar.SizeChanged += (_, _) => SizeDetails();
    }

    // Keep one complete row visible when the toolbar wraps in a short dock.
    private void SizeDetails() =>
        Details.MaxHeight = Math.Max(0, Bounds.Height - Toolbar.DesiredSize.Height - MessagesList.MinHeight);

    internal ConsoleViewModel Model { get; } = new();
    internal event Action<ConsoleEntry, string>? Locate;
    internal event Action? RefreshRequested;
    internal event Action? ReturnRequested;

    private void OnIssues(object? sender, RoutedEventArgs e)
    {
        Model.ShowHistory = false;
        Issues.IsChecked = true;
    }

    private void OnHistory(object? sender, RoutedEventArgs e)
    {
        Model.ShowHistory = true;
        History.IsChecked = true;
    }

    private void Navigate(string target)
    {
        if (Model.Selected is { } item)
        {
            Locate?.Invoke(item, target);
        }
    }

    private void OnTimeline(object? sender, RoutedEventArgs e) => Navigate("Timeline");
    private void OnGraph(object? sender, RoutedEventArgs e) => Navigate("Graph");
    private void OnAsset(object? sender, RoutedEventArgs e) => Navigate("Asset");
    private void OnRefresh(object? sender, RoutedEventArgs e) => RefreshRequested?.Invoke();
    private void OnReturn(object? sender, RoutedEventArgs e) => ReturnRequested?.Invoke();
    private void OnDoubleTapped(object? sender, TappedEventArgs e) => Navigate("Default");

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (Model.Selected is { } item && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(item.Details);
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Navigate("Default");
            e.Handled = true;
        }
        else if (e.Key == Key.C && e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta)
        {
            OnCopy(sender, e);
            e.Handled = true;
        }
    }
}
