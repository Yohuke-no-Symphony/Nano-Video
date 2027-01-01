using Avalonia.Controls;

namespace Guides;

public sealed partial class GuideView : UserControl, IDisposable
{
    public GuideView()
    {
        InitializeComponent();
    }

    public void Dispose() => (DataContext as GuideViewModel)?.Dispose();
}
