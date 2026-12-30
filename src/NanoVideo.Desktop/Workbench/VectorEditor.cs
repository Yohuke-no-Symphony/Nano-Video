using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;

namespace NanoVideo.Desktop.Workbench;

internal sealed class VectorEditor : Grid
{
    public VectorEditor(TextBox x, TextBox y, double step = 1) : this([x, y], step, ["X", "Y"])
    {
    }

    public VectorEditor(IReadOnlyList<TextBox> inputs, double step, IReadOnlyList<string> axes)
    {
        if (inputs.Count is < 2 or > 4 || inputs.Count != axes.Count)
        {
            throw new ArgumentException(nameof(axes));
        }
        ColumnDefinitions = new(string.Join(",", Enumerable.Repeat("Auto,*", inputs.Count)));
        ColumnSpacing = 3;
        string[] colors = ["#F19B91", "#8AD5BF", "#91B8F5", "#C5A1FF"];
        Labels = inputs.Select((input, index) => Axis(input, axes[index], index * 2, colors[index])).ToArray();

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

    public IReadOnlyList<NumericDragLabel> Labels { get; }
    public NumericDragLabel XLabel => Labels[0];
    public NumericDragLabel YLabel => Labels[1];
}
