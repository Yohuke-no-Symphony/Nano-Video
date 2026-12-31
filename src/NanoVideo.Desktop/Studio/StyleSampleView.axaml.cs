using Avalonia.Controls;
using Avalonia.Input;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StyleSampleView : UserControl
{
    public StyleSampleView(string sample, Func<string, Control> render, Action<string> save)
    {
        InitializeComponent();
        var field = InspectorStyleSample;
        field.Text = sample;
        Sample.Content = render(sample);
        field.GotFocus += (_, _) =>
        {
            field.Opacity = 1;
            field.SelectAll();
        };
        field.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                if (e.Key == Key.Escape)
                {
                    field.Text = sample;
                }
                Focus();
                e.Handled = true;
            }
        };
        field.LostFocus += (_, _) =>
        {
            field.Opacity = 0;
            sample = (field.Text ?? "").ReplaceLineEndings(" ");
            save(sample);
            Sample.Content = render(sample);
        };
    }
}
