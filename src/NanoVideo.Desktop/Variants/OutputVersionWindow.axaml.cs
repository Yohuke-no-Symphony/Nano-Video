using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Variants;

internal sealed partial class OutputVersionWindow : Window
{
    internal OutputVersionWindow(OutputVersionViewModel model)
    {
        InitializeComponent();
        WindowHeader.Attach(this);
        DataContext = model;
    }

    private async void OnCopy(object? sender, RoutedEventArgs e)
    {
        if (DataContext is OutputVersionViewModel { VersionId: { } id } && Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(id);
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(OutputVersionAction.Cancel);
    private void OnRepair(object? sender, RoutedEventArgs e) => Close(OutputVersionAction.Repair);
    private void OnResolve(object? sender, RoutedEventArgs e) => Close(OutputVersionAction.Resolve);
    private void OnClean(object? sender, RoutedEventArgs e) => Close(OutputVersionAction.Clean);
    private void OnExport(object? sender, RoutedEventArgs e) => Close(OutputVersionAction.Export);
    private void OnRetain(object? sender, RoutedEventArgs e) => Close(OutputVersionAction.Retain);
}
