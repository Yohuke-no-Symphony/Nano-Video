using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.ColorEditing;

internal static class ColorField
{
    public static TextBox Create(string text, bool allowAlpha)
    {
        var input = new TextBox { Text = text, MinWidth = 0, Padding = new(4, 3) };
        Attach(input, allowAlpha);
        return input;
    }

    internal static void Attach(TextBox input, bool allowAlpha)
    {
        var picker = WorkbenchTemplates.ColorSwatch();
        UiLanguage.Bind(picker, AutomationProperties.NameProperty, allowAlpha ? "ColorChoosePrimary" : "ColorChooseSecondary");
        input.InnerLeftContent = picker;
        var lastValid = Color.FromRgb(255, 255, 255);
        void Refresh()
        {
            if (Color.TryParse(input.Text, out var color))
            {
                lastValid = allowAlpha ? color : Color.FromRgb(color.R, color.G, color.B);
                picker.Tag = new SolidColorBrush(lastValid);
            }
            else
            {
                picker.Tag = null;
            }
        }

        input.TextChanged += (_, _) => Refresh();
        picker.Click += async (_, _) =>
        {
            var original = input.Text;
            Refresh();
            var draft = new ColorDraft(lastValid, allowAlpha);
            draft.Preview += value => input.Text = value;
            var dialog = new ColorDialog { DataContext = draft };
            input.Text = await dialog.ShowDialog<string?>((Window)TopLevel.GetTopLevel(input)!) ?? original;
        };
        Refresh();
    }
}
