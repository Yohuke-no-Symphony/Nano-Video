using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;

namespace NanoVideo.Desktop.Workbench;

internal sealed class CanvasSizeEditor : UserControl
{
    public static readonly StyledProperty<string> PixelWidthProperty =
        AvaloniaProperty.Register<CanvasSizeEditor, string>(nameof(PixelWidth), "");
    public static readonly StyledProperty<string> PixelHeightProperty =
        AvaloniaProperty.Register<CanvasSizeEditor, string>(nameof(PixelHeight), "");

    public CanvasSizeEditor()
    {
        var editor = new VectorEditor(WidthField, HeightField, 2);
        foreach (var axis in editor.Labels)
        {
            axis.Minimum = 2;
            axis.SnapToStep = true;
        }
        WidthField[!TextBox.TextProperty] = this[!!PixelWidthProperty];
        HeightField[!TextBox.TextProperty] = this[!!PixelHeightProperty];
        Describe(WidthField, "CanvasWidth");
        Describe(HeightField, "CanvasHeight");
        Content = editor;
    }

    public TextBox WidthField { get; } = new();
    public TextBox HeightField { get; } = new();

    public string PixelWidth
    {
        get => GetValue(PixelWidthProperty);
        set => SetValue(PixelWidthProperty, value);
    }

    public string PixelHeight
    {
        get => GetValue(PixelHeightProperty);
        set => SetValue(PixelHeightProperty, value);
    }

    private static void Describe(TextBox field, string key)
    {
        UiLanguage.Bind(field, AutomationProperties.NameProperty, key);
        UiLanguage.Bind(field, ToolTip.TipProperty, key);
    }
}
