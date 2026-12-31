using Avalonia;
using Avalonia.Controls;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class WindowHeader : UserControl
{
    private const double MINIMUM_CAPTION_WIDTH = 160;

    public WindowHeader()
    {
        InitializeComponent();
        TitleBar.Caption = Caption;
    }

    public Control? MenuContent
    {
        get => (Control?)MenuHost.Content;
        set => MenuHost.Content = value;
    }

    public Control? ActionContent
    {
        get => (Control?)ActionHost.Content;
        set => ActionHost.Content = value;
    }

    public Control? SearchContent
    {
        get => (Control?)SearchHost.Content;
        set => SearchHost.Content = value;
    }

    internal void Connect(Window window)
    {
        Caption.Bind(TextBlock.TextProperty, window.GetObservable(Window.TitleProperty));
        if (SearchContent is { } search)
        {
            TitleBar.SizeChanged += (_, _) =>
            {
                var width = TitleBar.Bounds.Width - MenuHost.DesiredSize.Width - ActionHost.DesiredSize.Width;
                var compact = width < search.Width + MINIMUM_CAPTION_WIDTH;
                if (Grid.GetRow(SearchHost) == (compact ? 1 : 0))
                {
                    return;
                }

                Grid.SetRow(SearchHost, compact ? 1 : 0);
                Grid.SetColumn(SearchHost, compact ? 0 : 2);
                Grid.SetColumnSpan(SearchHost, compact ? TitleBar.ColumnDefinitions.Count : 1);
                SearchHost.Margin = compact ? new(0, 0, 0, 6) : new(8, 0, 0, 0);
            };
        }
        _ = new TitleBarChrome(window, TitleBar);
    }

    internal static Window Attach(Window window)
    {
        var body = (Control)window.Content!;
        window.Content = null;
        var layout = WorkbenchTemplates.WindowLayout();
        ((WindowHeader)layout.Children[0]).Connect(window);
        Grid.SetRow(body, 1);
        layout.Children.Add(body);
        window.Content = layout;
        // The former native caption did not consume any of the dialog's client area.
        if (double.IsFinite(window.Height))
        {
            window.Height += TitleBarChrome.MINIMUM_HEIGHT;
        }
        if (window.MinHeight > 0)
        {
            window.MinHeight += TitleBarChrome.MINIMUM_HEIGHT;
        }
        return window;
    }
}
