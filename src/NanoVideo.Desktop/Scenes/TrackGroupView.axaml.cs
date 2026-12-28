using Avalonia.Controls;

namespace NanoVideo.Desktop.Scenes;

public sealed partial class TrackGroupView : UserControl
{
    public TrackGroupView()
    {
        InitializeComponent();
        ColorEditing.ColorField.Attach(ColorInput, true);
    }
}
