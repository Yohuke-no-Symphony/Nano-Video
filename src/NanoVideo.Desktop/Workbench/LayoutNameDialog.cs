using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

internal sealed class LayoutNameDialog : Window
{
    public LayoutNameDialog(string title, string? initial, Action<string> accept, bool confirm = false)
    {
        Title = title;
        Width = 360;
        SizeToContent = SizeToContent.Height;
        CanResize = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        TextBox input = new() { Text = initial, PlaceholderText = UiLanguage.Get("LayoutName"), IsVisible = !confirm };
        TextBlock status = new()
        {
            Foreground = Brushes.Salmon,
            IsVisible = false,
            TextWrapping = TextWrapping.Wrap
        };
        Button ok = new() { Content = UiLanguage.Get("Ok"), IsDefault = true };
        ok.Classes.Add("accent");
        Button cancel = new() { Content = UiLanguage.Get("Cancel"), IsCancel = true };
        cancel.Click += (_, _) => Close();
        ok.Click += (_, _) =>
        {
            try
            {
                accept(input.Text ?? string.Empty);
                Close();
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                status.Text = ex.Message;
                status.IsVisible = true;
            }
        };

        Content = new StackPanel
        {
            Margin = new Thickness(20),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = title, FontWeight = FontWeight.Medium, TextWrapping = TextWrapping.Wrap },
                input,
                status,
                new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 8,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    Children = { cancel, ok }
                }
            }
        };

        WindowHeader.Attach(this);
        Opened += (_, _) =>
        {
            if (!confirm)
            {
                input.Focus();
                input.SelectAll();
            }
        };
    }
}
