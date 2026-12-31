using Avalonia.Controls;
using Avalonia.Metadata;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigMotionPanel : UserControl
{
    public RigMotionPanel()
    {
        InitializeComponent();
    }

    [Content]
    public Control? Editor
    {
        get => EditorHost.Child;
        set => EditorHost.Child = value;
    }
}
