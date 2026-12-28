using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

internal sealed class VectorEditor : Grid
{
    public VectorEditor(TextBox x, TextBox y, double step = 1)
    {
        ColumnDefinitions = new("Auto,*,Auto,*");
        ColumnSpacing = 3;
        XLabel = Axis(x, "X", 0, "#F19B91");
        YLabel = Axis(y, "Y", 2, "#8AD5BF");

        NumericDragLabel Axis(TextBox input, string axis, int column, string color)
        {
            var title = new NumericDragLabel(input, step)
            {
                Text = axis, Foreground = Brush.Parse(color), TextAlignment = TextAlignment.Center,
                IsEnabled = input.IsEnabled
            };
            input.MinWidth = 28;
            input.Padding = new Thickness(4, 3);
            input.FontSize = 12;
            input.SetValue(AutomationProperties.NameProperty, axis);
            SetColumn(title, column);
            SetColumn(input, column + 1);
            Children.Add(title);
            Children.Add(input);
            return title;
        }
    }

    public NumericDragLabel XLabel { get; }
    public NumericDragLabel YLabel { get; }
}
