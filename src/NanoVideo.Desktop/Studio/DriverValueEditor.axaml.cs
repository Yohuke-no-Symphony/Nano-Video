using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class DriverValueEditor : UserControl
{
    private TextBox[] fields = [];

    public DriverValueEditor()
    {
        InitializeComponent();
    }

    public DriverValueEditor(string title, int count, PropertyValue value) : this()
    {
        Configure(title, count, value);
    }

    internal void Configure(string title, int count, PropertyValue value, bool range = false)
    {
        Row.Children.Clear();
        VectorHost.Content = null;
        var vector = count > 1 && !range;
        Row.IsVisible = !vector;
        VectorHost.IsVisible = vector;
        Row.Columns = count;
        var template = (IDataTemplate)Resources["Channel"]!;
        fields = Enumerable.Range(0, count).Select(_ => (TextBox)template.Build(null)!).ToArray();
        var axes = (count == 2 ? "XY" : "RGBA")[..count].Select(axis => axis.ToString()).ToArray();
        if (vector)
        {
            VectorHost.Content = new VectorEditor(fields, .01, axes);
        }
        for (var i = 0; i < fields.Length; i++)
        {
            var channel = count == 1 ? "" : " " + axes[i];
            var input = fields[i];
            input.Text = value[value.Count == 1 ? 0 : i].ToString("R");
            UiLanguage.Bind(input, AutomationProperties.NameProperty, () => UiLanguage.Get(title) + channel);
            if (!vector)
            {
                input.Margin = new Thickness(i > 0 ? 3 : 0, 0, 0, 0);
                Row.Children.Add(input);
            }
        }
    }

    internal void ConfigureTime(string title, FrameRate? rate, params VideoTime[] values)
    {
        Row.Children.Clear();
        Row.Columns = values.Length;
        VectorHost.IsVisible = false;
        fields = new TextBox[values.Length];
        for (var i = 0; i < fields.Length; i++)
        {
            var drawer = new VideoTimeDrawer
            {
                Draft = values[i].ToString(), Rate = rate is null ? null : VideoFormats.FormatRate(rate),
                Margin = new Thickness(i > 0 ? 3 : 0, 0, 0, 0)
            };
            UiLanguage.Bind(drawer, AutomationProperties.NameProperty,
                values.Length == 1 ? title : i == 0 ? "InPoint" : "OutPoint");
            fields[i] = drawer;
            Row.Children.Add(drawer);
        }
    }

    public void SetValue(PropertyValue value)
    {
        for (var i = 0; i < fields.Length; i++)
        {
            if (fields[i] is VideoTimeDrawer drawer)
            {
                drawer.Draft = value[i].ToString("R");
            }
            else
            {
                fields[i].Text = value[i].ToString("R");
            }
        }
    }

    public PropertyValue Read()
    {
        double Number(int index)
        {
            var text = fields[index] is VideoTimeDrawer drawer ? drawer.Draft : fields[index].Text;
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
