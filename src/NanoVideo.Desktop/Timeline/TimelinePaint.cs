using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal static class TimelinePaint
{
    public static IBrush Accent => WorkbenchTheme.Brush("WorkbenchAccent");
    public static IBrush Muted => WorkbenchTheme.Brush("WorkbenchMuted");
    public static IBrush Text => WorkbenchTheme.Brush("WorkbenchText");
    public static Pen Edge => WorkbenchTheme.Stroke("WorkbenchTrackBorder");
    public static Pen Active => WorkbenchTheme.Stroke("WorkbenchAccent", 1.6);
    public static Pen VectorX => WorkbenchTheme.Stroke("WorkbenchCurveX", 1.6);
    public static Pen VectorY => WorkbenchTheme.Stroke("WorkbenchCurveY", 1.6);
    public static Pen VectorZ => WorkbenchTheme.Stroke("WorkbenchCurveZ", 1.6);
    public static Pen Playhead => WorkbenchTheme.Stroke("WorkbenchPlayhead", 1.4);
    public static IBrush Neutral => WorkbenchTheme.Brush("WorkbenchMuted");
    public static IBrush Effect => WorkbenchTheme.Brush("WorkbenchPortMaterial");
    public static IBrush Transition => WorkbenchTheme.Brush("WorkbenchWarning");
    public static Pen Grid => WorkbenchTheme.Stroke("WorkbenchTimeGrid");
    public static Pen Connector => WorkbenchTheme.Stroke("WorkbenchGuide");
    private static readonly Dictionary<string, Geometry> icons = [];

    public static void Icon(DrawingContext context, string name, double x, double y, IBrush color, double size = 14)
    {
        if (!icons.TryGetValue(name, out var geometry))
        {
            geometry = WorkbenchIcon.GeometryFor(name);
            icons.Add(name, geometry);
        }
        using var transform = context.PushTransform(Matrix.CreateScale(size / 24, size / 24) *
            Matrix.CreateTranslation(x - size / 2, y - size / 2));
        context.DrawGeometry(color, null, geometry);
    }

    public static void Label(DrawingContext context, string label, double x, double y, double width,
        IBrush? color = null, double size = 12)
    {
        if (width < 5 || string.IsNullOrWhiteSpace(label))
        {
            return;
        }
        using var layout = new TextLayout(label, Typeface.Default, size, color ?? Text,
            textWrapping: TextWrapping.NoWrap, textTrimming: TextTrimming.CharacterEllipsis, maxWidth: width);
        layout.Draw(context, new(x, y - layout.Height / 2));
    }

    public static void Diamond(DrawingContext context, Point point, bool selected)
    {
        using var transform = context.PushTransform(Matrix.CreateRotation(Math.PI / 4) * Matrix.CreateTranslation(point));
        context.FillRectangle(selected ? Accent : WorkbenchTheme.Brush("WorkbenchKeyframe"), new(-3.5, -3.5, 7, 7));
    }
}
