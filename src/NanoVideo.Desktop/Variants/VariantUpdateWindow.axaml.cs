using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Variants;

internal sealed partial class VariantUpdateWindow : Window
{
    internal VariantUpdateWindow(ProjectFile file, CompositionUpdate update, double seconds, bool trusted)
    {
        InitializeComponent();
        WindowHeader.Attach(this);
        Model = new(file, update, seconds, trusted);
        DataContext = Model;
        Opened += (_, _) => Model.StartPreview();
        Closed += (_, _) => Cleanup = Model.DisposeAsync().AsTask();
    }

    internal VariantUpdateViewModel Model { get; }
    internal Task Cleanup { get; private set; } = Task.CompletedTask;

    private void OnApply(object? sender, RoutedEventArgs e)
    {
        if (Model.CanApply)
        {
            Close(Model.Update);
        }
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(null);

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
