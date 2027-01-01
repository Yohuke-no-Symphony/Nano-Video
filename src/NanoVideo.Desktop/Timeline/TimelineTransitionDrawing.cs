using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal static class TimelineTransitionDrawing
{
    private const double HEIGHT = 20;
    private const double ICON = 14;
    private const double MIN_ICON_WIDTH = 12;
    private const double MIN_WIDTH = 4;
    private const double GAP = 4;
    private const double PADDING = 7;
    private static IBrush Fill => WorkbenchTheme.Brush("WorkbenchTransition");
    private static IBrush SelectedFill => WorkbenchTheme.Brush("WorkbenchClipSelected");
    private static IBrush DormantFill => WorkbenchTheme.Brush("WorkbenchSection");
    private static Pen EdgePen => WorkbenchTheme.Stroke("WorkbenchTrackBorder");

    public static void Draw(DrawingContext context, Rect span, double viewportLeft, double viewportRight, string name,
        bool enabled, bool selected)
    {
        var tint = !enabled ? TimelinePaint.Neutral : selected ? TimelinePaint.Accent : TimelinePaint.Transition;
        var width = Math.Max(MIN_WIDTH, span.Width);
        var area = new Rect(span.Center.X - width / 2, span.Center.Y - HEIGHT / 2, width, HEIGHT);
        var outline = selected ? TimelinePaint.Active : EdgePen;
        var background = !enabled ? DormantFill : selected ? SelectedFill : Fill;
        context.DrawRectangle(background, outline, area, 3, 3);
        if (width < MIN_ICON_WIDTH)
        {
            context.FillRectangle(tint, new(span.Center.X - 1.5, area.Y + 1, 3, HEIGHT - 2), 1.5f);
            return;
        }

        var left = Math.Max(viewportLeft, area.Left);
        var right = Math.Min(viewportRight, area.Right);
        var center = (left + right) / 2;
        var available = right - left;
        if (available < MIN_ICON_WIDTH)
        {
            return;
        }
        if (available >= ICON + 2 * PADDING)
        {
            using var label = new TextLayout(name, Typeface.Default, 11, tint);
            if (label.Height <= HEIGHT && label.Width + 2 * PADDING <= available)
            {
                var iconWidth = label.Width + ICON + GAP + 2 * PADDING <= available ? ICON + GAP : 0;
                var x = center - (iconWidth + label.Width) / 2;
                if (iconWidth > 0)
                {
                    TimelinePaint.Icon(context, "Transition", x + ICON / 2, area.Center.Y, tint);
                }
                label.Draw(context, new(x + iconWidth, area.Center.Y - label.Height / 2));
                return;
            }
        }
        TimelinePaint.Icon(context, "Transition", center, area.Center.Y, tint, Math.Min(ICON, available - 2));
    }
}
