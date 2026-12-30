using Avalonia;
using Avalonia.Controls;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class WindowHeader : UserControl
{
    public WindowHeader()
    {
        InitializeComponent();
    }

    internal static Window Attach(Window window)
    {
        var body = (Control)window.Content!;
        window.Content = null;
        var header = new WindowHeader();
        header.Caption.Bind(TextBlock.TextProperty, window.GetObservable(Window.TitleProperty));
        Grid.SetRow(body, 1);
        window.Content = new Grid { RowDefinitions = new("Auto,*"), Children = { header, body } };
        // The former native caption did not consume any of the dialog's client area.
        if (double.IsFinite(window.Height))
        {
            window.Height += TitleBarChrome.MINIMUM_HEIGHT;
        }
        if (window.MinHeight > 0)
        {
            window.MinHeight += TitleBarChrome.MINIMUM_HEIGHT;
        }
        _ = new TitleBarChrome(window, header.HeaderBar, header.TitleBar);
        return window;
    }
}
