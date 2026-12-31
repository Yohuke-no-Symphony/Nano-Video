using Avalonia.Controls;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigInspector : UserControl
{
    public Panel Fields => ChannelField;

    public RigInspector()
    {
        InitializeComponent();
    }
}
