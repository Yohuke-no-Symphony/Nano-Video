using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace NanoVideo.Desktop.Effects;

internal sealed partial class EffectImportWindow : Window
{
    public EffectImportWindow(EffectImportViewModel model)
    {
        InitializeComponent();
        DataContext = model;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(0);
    private void OnImport(object? sender, RoutedEventArgs e) => Close(1);
    private void OnUpdate(object? sender, RoutedEventArgs e) => Close(2);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape)
        {
            e.Handled = true;
            Close(0);
        }
    }
}
