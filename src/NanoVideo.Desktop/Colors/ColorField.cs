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
        var sample = new Border();
        var pattern = new Grid
        {
            ColumnDefinitions = new("*,*"), RowDefinitions = new("*,*"), Background = Brushes.LightGray
        };
        var corner = new Border { Background = Brushes.Gray };
        Grid.SetRow(corner, 1);
        Grid.SetColumn(corner, 1);
        pattern.Children.Add(new Border { Background = Brushes.Gray });
        pattern.Children.Add(corner);
        var picker = new Button
        {
            Classes = { "tool" }, Width = 26, Height = 24, MinHeight = 0, Margin = new(2, 0, 0, 0),
            Content = new Border
            {
                Width = 18, Height = 18, CornerRadius = new(3), ClipToBounds = true,
                Child = new Panel { Children = { pattern, sample } }
            }
        };
        UiLanguage.Bind(picker, ToolTip.TipProperty, "ColorChoose");
        UiLanguage.Bind(picker, AutomationProperties.NameProperty, allowAlpha ? "ColorChoosePrimary" : "ColorChooseSecondary");
        input.InnerLeftContent = picker;
        var lastValid = Color.FromRgb(255, 255, 255);
        void Refresh()
        {
            if (Color.TryParse(input.Text, out var color))
            {
                lastValid = allowAlpha ? color : Color.FromRgb(color.R, color.G, color.B);
                sample.Background = new SolidColorBrush(lastValid);
            }
            else
            {
                sample.Background = null;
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
