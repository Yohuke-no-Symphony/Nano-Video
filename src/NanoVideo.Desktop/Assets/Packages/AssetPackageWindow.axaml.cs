using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal sealed partial class AssetPackageWindow : Window
{
    public AssetPackageWindow(AssetPackageViewModel model)
    {
        InitializeComponent();
        WindowHeader.Attach(this);
        DataContext = model;
        Closed += (_, _) => model.CancelReview();
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
    private void OnConfirm(object? sender, RoutedEventArgs e) => Close(true);

    private void OnAll(object? sender, RoutedEventArgs e) => ((AssetPackageViewModel)DataContext!).SelectAll(true);
    private void OnNone(object? sender, RoutedEventArgs e) => ((AssetPackageViewModel)DataContext!).SelectAll(false);

    private void OnToggle(object? sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: AssetPackageRow row } box)
        {
            row.Toggle();
            box.SetCurrentValue(CheckBox.IsCheckedProperty, row.Checked);
        }
    }

    private void OnExpand(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: AssetPackageRow row })
        {
            row.Expand();
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape)
        {
            e.Handled = true;
            Close(false);
        }
    }
}
