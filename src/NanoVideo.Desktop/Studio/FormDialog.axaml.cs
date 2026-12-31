using Avalonia.Controls;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class FormDialog : Window
{
    internal FormDialog(string title, Control body, double width)
    {
        InitializeComponent();
        Title = title;
        Body.Child = body;
        Width = width;
        WindowHeader.Attach(this);
    }
}
