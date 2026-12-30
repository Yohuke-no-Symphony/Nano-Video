using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Compositions;

internal sealed partial class CompositionResourceWindow : Window
{
    internal CompositionResourceWindow(CompositionResourceViewModel model)
    {
        InitializeComponent();
        WindowHeader.Attach(this);
        DataContext = Model = model;
        Opened += (_, _) =>
        {
            TitleField.Focus();
            TitleField.SelectAll();
        };
        Closed += (_, _) => Model.Dispose();
    }

    internal CompositionResourceViewModel Model { get; }

    private void OnCreate(object? sender, RoutedEventArgs args)
    {
        if (Model.Plan is { } plan)
        {
            Close(plan);
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs args) => Close(null);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (!e.Handled && e.Key == Key.Escape)
        {
            e.Handled = true;
            Close(null);
        }
    }
}
