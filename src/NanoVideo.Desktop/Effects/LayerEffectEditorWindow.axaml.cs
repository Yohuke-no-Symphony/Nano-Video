using Avalonia.Controls;
using Avalonia.Interactivity;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Effects;

internal sealed partial class LayerEffectEditorWindow : Window
{
    private readonly LayerEffectEditorViewModel model;

    public LayerEffectEditorWindow(LayerEffectEditorViewModel model)
    {
        this.model = model;
        InitializeComponent();
        WindowHeader.Attach(this);
        DataContext = model;
        Opened += (_, _) =>
        {
            EffectName.Focus();
            EffectName.SelectAll();
        };
        Closed += (_, _) => model.Dispose();
    }

    private void AddConnection(object? sender, RoutedEventArgs e) => model.AddConnection();

    private void RemoveConnection(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: LayerEffectConnection item })
        {
            model.RemoveConnection(item);
        }
    }

    private void Earlier(object? sender, RoutedEventArgs e) => Move(sender, -1);
    private void Later(object? sender, RoutedEventArgs e) => Move(sender, 1);

    private void Move(object? sender, int direction)
    {
        if (sender is Control { DataContext: LayerEffectStep item })
        {
            model.MoveStep(item, direction);
        }
    }

    private async void Preview(object? sender, RoutedEventArgs e) => await model.PreviewAsync();

    private void Confirm(object? sender, RoutedEventArgs e)
    {
        if (model.CanSave)
        {
            Close(true);
        }
    }

    private void Cancel(object? sender, RoutedEventArgs e) => Close(false);
}
