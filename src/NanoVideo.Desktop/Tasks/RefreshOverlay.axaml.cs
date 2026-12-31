using Avalonia.Controls;

namespace NanoVideo.Desktop.Tasks;

public sealed partial class RefreshOverlay : UserControl
{
    public RefreshOverlay()
    {
        // The window receives its workbench model before the controller supplies the task center.
        DataContext = null;
        InitializeComponent();
    }
}
