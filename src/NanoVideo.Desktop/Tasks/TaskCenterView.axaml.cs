using Avalonia.Controls;

namespace NanoVideo.Desktop.Tasks;

public sealed partial class TaskCenterView : UserControl
{
    public TaskCenterView()
    {
        DataContext = null;
        InitializeComponent();
        DetachedFromVisualTree += (_, _) => TasksButton.Flyout!.Hide();
    }

    internal void ShowTasks() => TasksButton.Flyout!.ShowAt(TasksButton);
}
