using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

internal sealed partial class LayoutNameDialog : Window
{
    public LayoutNameDialog(string title, string? initial, Action<string> accept, bool confirm = false)
    {
        InitializeComponent();
        Title = title;
        Input.Text = initial;
        Input.IsVisible = !confirm;
        Cancel.Click += (_, _) => Close();
        Accept.Click += (_, _) =>
        {
            try
            {
                accept(Input.Text ?? string.Empty);
                Close();
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                Status.Text = ex.Message;
                Status.IsVisible = true;
            }
        };

        WindowHeader.Attach(this);
        Opened += (_, _) =>
        {
            if (!confirm)
            {
                Input.Focus();
                Input.SelectAll();
            }
        };
    }
}
