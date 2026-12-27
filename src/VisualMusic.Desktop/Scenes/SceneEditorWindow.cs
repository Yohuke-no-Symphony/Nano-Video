using Avalonia.Controls;
using Avalonia.Media;
using VisualMusic.Application.Projects;

namespace VisualMusic.Desktop.Scenes;

public sealed class SceneEditorWindow : Window
{
    public SceneEditorWindow(ProjectFile file, double currentSeconds)
    {
        Title = "场景与镜头";
        Width = 910;
        Height = 660;
        MinWidth = 690;
        MinHeight = 470;
        Background = Brush.Parse("#1B1D20");
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SceneEditorViewModel model = new(file, currentSeconds);
        model.CloseRequested += result => Close(result);
        DataContext = model;
        Content = new SceneEditorView();
    }
}
