using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal static class TimelinePaint
{
    public static readonly IBrush Accent = Brush.Parse("#73D8C1");
    public static readonly IBrush Muted = Brush.Parse("#A3ABB3");
    public static readonly IBrush Text = Brush.Parse("#E5EBEF");
    public static readonly Pen Edge = new(Brush.Parse("#41454C"));
    public static readonly Pen Active = new(Accent, 1.6);
    public static readonly Pen VectorY = new(Brush.Parse("#C5A1FF"), 1.6);
    public static readonly Pen VectorZ = new(Brush.Parse("#F3A391"), 1.6);
    public static readonly Pen Playhead = new(Brush.Parse("#FFCA7E"), 1.4);
    public static readonly IBrush Neutral = Brush.Parse("#848C98");
    public static readonly IBrush Effect = Brush.Parse("#B69AE8");
    public static readonly IBrush Transition = Brush.Parse("#ECBB80");
    public static readonly Pen Grid = new(Brush.Parse("#0EFFFFFF"));
    public static readonly Pen Connector = new(Brush.Parse("#56616C"));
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
        context.FillRectangle(selected ? Accent : Text, new(-3.5, -3.5, 7, 7));
    }
}
