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
        ColumnSpacing = 2;
        string[] colors = ["#F19B91", "#8AD5BF", "#91B8F5", "#C5A1FF"];
        Labels = inputs.Select((input, index) => Axis(input, axes[index], index * 2, colors[index])).ToArray();

        NumericDragLabel Axis(TextBox input, string axis, int column, string color)
        {
            var title = new NumericDragLabel(input, step)
            {
                Text = axis, Foreground = Brush.Parse(color), TextAlignment = TextAlignment.Center,
                IsEnabled = input.IsEnabled, MinWidth = 14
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

    internal double MinimumLineWidth => Labels.Sum(label => label.MinWidth + label.Input.MinWidth) +
        (Labels.Count * 2 - 1) * ColumnSpacing;

    internal void StackAxes(bool stacked)
    {
        if (stacked == (RowDefinitions.Count > 1))
        {
            return;
        }
        ColumnDefinitions = new(string.Join(",", Enumerable.Repeat("Auto,*", stacked ? 1 : Labels.Count)));
        RowDefinitions = new(string.Join(",", Enumerable.Repeat("Auto", stacked ? Labels.Count : 1)));
        for (var i = 0; i < Labels.Count; i++)
        {
            var label = Labels[i];
            SetColumn(label, stacked ? 0 : i * 2);
            SetColumn(label.Input, stacked ? 1 : i * 2 + 1);
            SetRow(label, stacked ? i : 0);
            SetRow(label.Input, stacked ? i : 0);
        }
    }
}
