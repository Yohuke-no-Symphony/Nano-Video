using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed class DriverValueEditor : UserControl
{
    private readonly TextBox[] fields;

    public DriverValueEditor(string title, int count, PropertyValue value)
    {
        var row = new UniformGrid { Columns = count, Rows = 1 };
        fields = new TextBox[count];
        for (var i = 0; i < fields.Length; i++)
        {
            var channel = count == 1 ? "" : " " + (count == 2 ? "XY" : "RGBA")[i];
            var input = new TextBox
            {
                Text = value[value.Count == 1 ? 0 : i].ToString("R"),
                Margin = new Thickness(i > 0 ? 3 : 0, 0, 0, 0)
            };
            AutomationProperties.SetName(input, UiLanguage.Get(title) + channel);
            fields[i] = input;
            row.Children.Add(input);
        }
        Content = row;
    }

    public void SetValue(PropertyValue value)
    {
        for (var i = 0; i < fields.Length; i++)
        {
            fields[i].Text = value[i].ToString("R");
        }
    }

    public PropertyValue Read()
    {
        double Number(int index)
        {
            var text = fields[index].Text;
            if ((!double.TryParse(text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) &&
                    !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value)) ||
                !double.IsFinite(value))
            {
                throw new InvalidDataException(UiLanguage.Get("DriverInvalidRange"));
            }
            return value;
        }
        return fields.Length switch
        {
            1 => new(Number(0)),
            2 => new(Number(0), Number(1)),
            3 => new(Number(0), Number(1), Number(2)),
            4 => new(Number(0), Number(1), Number(2), Number(3)),
            _ => throw new InvalidOperationException()
        };
    }
}
