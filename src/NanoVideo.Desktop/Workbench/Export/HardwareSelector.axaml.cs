using Avalonia.Controls;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class HardwareSelector : ComboBox
{
    protected override Type StyleKeyOverride => typeof(ComboBox);

    public HardwareSelector()
    {
        InitializeComponent();
    }
}
