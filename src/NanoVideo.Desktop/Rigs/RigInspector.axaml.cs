using Avalonia.Controls;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed partial class RigInspector : UserControl
{
    public Panel Fields => ChannelField;

    public RigInspector(AssetReferencePicker pose, AssetReferencePicker motion)
    {
        InitializeComponent();
        PoseRow.Editor = pose;
        MotionRow.Editor = motion;
    }
}
