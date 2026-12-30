using Avalonia.Controls;
using Avalonia.Interactivity;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.ScriptProjects;

internal sealed partial class EditorReviewWindow : Window
{
    public EditorReviewWindow(EditorReviewViewModel model)
    {
        InitializeComponent();
        WindowHeader.Attach(this);
        DataContext = model;
        Opened += (_, _) => model.RequestFrame();
        Closed += (_, _) => DataContext = null;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
    private void OnApply(object? sender, RoutedEventArgs e) => Close(true);
}
