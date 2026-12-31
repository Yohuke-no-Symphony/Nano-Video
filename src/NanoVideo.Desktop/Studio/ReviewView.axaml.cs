using Avalonia.Controls;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class ReviewView : UserControl
{
    public ReviewView(UiLabel? message = null, string? summary = null, double maxHeight = 400)
    {
        InitializeComponent();
        if (message is { } label)
        {
            label.Bind(Message, TextBlock.TextProperty);
            Message.IsVisible = true;
        }
        if (summary is not null)
        {
            Summary.Text = summary;
            Details.MaxHeight = maxHeight;
            Details.IsVisible = true;
        }
    }
}
