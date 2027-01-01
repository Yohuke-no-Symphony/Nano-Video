using Avalonia.Controls;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class LayerToolbar : UserControl
{
    public LayerToolbar(PlaybackViewModel model)
    {
        InitializeComponent();
        DataContext = model;
    }
}
