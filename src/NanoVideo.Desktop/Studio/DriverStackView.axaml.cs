using Avalonia.Controls;
using Avalonia.Threading;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class DriverStackView : UserControl
{
    public DriverStackView()
    {
        InitializeComponent();
        SizeChanged += (_, change) =>
        {
            if (change.PreviousSize.Height > 0 && change.NewSize.Height > change.PreviousSize.Height &&
                DataContext is DriverStackViewModel { Expanded: true })
            {
                Dispatcher.UIThread.Post(() => this.BringIntoView(), DispatcherPriority.Loaded);
            }
        };
    }
}
