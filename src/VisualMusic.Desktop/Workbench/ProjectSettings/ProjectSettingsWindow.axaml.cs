using Avalonia.Controls;
using Avalonia.Interactivity;
using VisualMusic.Core.Projects;

namespace VisualMusic.Desktop.Workbench;

internal sealed partial class ProjectSettingsWindow : Window
{
    private readonly ProjectSettingsViewModel model;
    private readonly Func<ProjectDocument> current;

    internal ProjectSettingsWindow(Func<ProjectDocument> current)
    {
        this.current = current;
        InitializeComponent();
        DataContext = model = new(current());
    }

    private void Apply(object? sender, RoutedEventArgs e)
    {
        if (model.Build(current()) is { } document)
        {
            Close(document);
        }
    }

    private void Cancel(object? sender, RoutedEventArgs e) => Close();
}
