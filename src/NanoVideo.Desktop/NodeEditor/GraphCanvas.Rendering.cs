using Avalonia;
using Avalonia.Media;
using Avalonia.Media.TextFormatting;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed partial class GraphCanvas
{
    private const double DIMMED_OPACITY = .35;
    private static IBrush BackgroundBrush => WorkbenchTheme.Brush("WorkbenchGraphCanvas");
    private static IBrush GridBrush => WorkbenchTheme.Brush("WorkbenchGraphGrid");
    private static IBrush SurfaceBrush => WorkbenchTheme.Brush("WorkbenchSurface");
    private static IBrush Header => WorkbenchTheme.Brush("WorkbenchNodeTitle");
    private static IBrush EdgeBrush => WorkbenchTheme.Brush("WorkbenchNodeBorder");
    private static IBrush TextBrush => WorkbenchTheme.Brush("WorkbenchText");
    private static IBrush MutedBrush => WorkbenchTheme.Brush("WorkbenchMuted");
    private static IBrush HighlightBrush => WorkbenchTheme.Brush("WorkbenchAccent");
    private static IBrush WarningBrush => WorkbenchTheme.Brush("WorkbenchError");
    private static IBrush BoxSelectionBrush => WorkbenchTheme.Brush("WorkbenchMarquee");
    private static IBrush GroupShadeBrush => WorkbenchTheme.Brush("WorkbenchGroupShade");
    private static IBrush VectorsBrush => WorkbenchTheme.Brush("WorkbenchPortVector");
    private static IBrush NumbersBrush => WorkbenchTheme.Brush("WorkbenchPortNumber");
    private static IBrush SeriesBrush => WorkbenchTheme.Brush("WorkbenchPortSeries");
    private static IBrush NotesBrush => WorkbenchTheme.Brush("WorkbenchPortNotes");
    private static IBrush LayersBrush => WorkbenchTheme.Brush("WorkbenchPortLayer");
    private static IBrush MaterialsBrush => WorkbenchTheme.Brush("WorkbenchPortMaterial");

    public override void Render(DrawingContext context)
    {
        var visible = new Rect(Bounds.Size);
        context.DrawRectangle(BackgroundBrush, null, visible);
        using var clipping = context.PushClip(visible);
        var pitch = 24 * Zoom;
        while (pitch < 13)
        {
            pitch *= 2;
        }

        var dots = GridBrush;
        for (var x = pan.X % pitch; x < visible.Width; x += pitch)
        {
            for (var y = pan.Y % pitch; y < visible.Height; y += pitch)
            {
                context.DrawEllipse(dots, null, new Point(x, y), .85, .85);
            }
        }

        using var viewport = context.PushTransform(Matrix.CreateScale(Zoom, Zoom) * Matrix.CreateTranslation(pan));
        var world = new Rect(ToWorld(visible.TopLeft), ToWorld(visible.BottomRight));

        foreach (var group in Scene.Expanded)
        {
            var area = GraphScene.GroupBounds(group.Select(card => card.Bounds.Translate(Offset(card.Members[0].Id))));
            context.DrawRectangle(GroupShadeBrush, new Pen(HighlightBrush, 1), area, 9, 9);
            Label(context, group[0].Members[0].GroupName ?? UiLanguage.Get("NodeGroup"), area.Left + 14, area.Top + 16,
                area.Width - 28, HighlightBrush, 13);
        }

        foreach (var wire in editor.Graph.Connections)
        {
            var from = Scene.Socket(wire.From, wire.Output, true);
            var to = Scene.Socket(wire.To, wire.Input, false);
            if (from is null || to is null)
            {
                continue;
            }
            var selected = editor.SelectedWire == wire;
            var invalid = editor.Inspection.InvalidConnections.Contains(wire);
            var color = invalid ? WarningBrush : selected ? TextBrush : Tint(from.Port.Type);
            var path = Curve(from.Position + Offset(wire.From), to.Position + Offset(wire.To));
            context.DrawGeometry(null, new Pen(color, selected ? 4 : 2.3), path);
        }

        foreach (var card in Scene.Cards)
        {
            var delta = Offset(card.Members[0].Id);
            if (world.Intersects(card.Bounds.Translate(delta).Inflate(8)))
            {
                using var offset = context.PushTransform(Matrix.CreateTranslation(delta));
                DrawCard(context, card);
            }
        }

        if (connection is not null)
        {
            var source = connection.Source;
            var end = hovered?.Position ?? ToWorld(cursor);
            var path = source.Port.IsOutput ? Curve(source.Position, end) : Curve(end, source.Position);
            var valid = hovered is null || connection.IsActive(hovered.Key);
            context.DrawGeometry(null, new Pen(valid ? Tint(source.Port.Type) : WarningBrush, 3), path);
        }

        if (gesture == GraphGesture.Marquee)
        {
            context.DrawRectangle(BoxSelectionBrush, new Pen(HighlightBrush, 1 / Zoom), Marquee);
        }
    }

    private void DrawCard(DrawingContext context, NodeCard card)
    {
        var bounds = card.Bounds;
        var dimCard = connection is not null && !card.Sockets.Any(socket => connection.IsActive(socket.Key));
        if (dimCard)
        {
            context.DrawRectangle(BackgroundBrush, null, bounds, 7, 7);
        }
        using (dimCard ? context.PushOpacity(DIMMED_OPACITY) : default)
        {
            DrawCardBody(context, card, dimCard);
        }

        foreach (var socket in card.Sockets)
        {
            var dimPort = dimCard || connection?.IsActive(socket.Key) == false;
            var hoveredPort = !dimPort && hovered == socket;
            var radius = hoveredPort ? 7.5 : 5.5;
            if (dimPort)
            {
                context.DrawEllipse(BackgroundBrush, null, socket.Position, radius, radius);
            }
            using var portOpacity = dimPort ? context.PushOpacity(DIMMED_OPACITY) : default;
            var color = Tint(socket.Port.Type);
            context.DrawEllipse(color, new Pen(hoveredPort ? TextBrush : BackgroundBrush, 1.5), socket.Position, radius, radius);
            var direction = socket.Port.IsOutput ? -1 : 1;
            var x = socket.Position.X + direction * (socket.Component ? 28 : 13);
            if (socket.Port.Type == "Vector2")
            {
                var arrow = socket.Toggle.Center;
                var pen = new Pen(color, 1.5);
                var tip = socket.Expanded ? new Vector(0, 2) : new Vector(direction * 2, 0);
                var side = socket.Expanded ? new Vector(4, -2) : new Vector(-direction * 2, 4);
                context.DrawLine(pen, arrow + side, arrow + tip);
                context.DrawLine(pen, arrow + (socket.Expanded ? new Vector(-4, -2) : new Vector(-direction * 2, -4)), arrow + tip);
                x += direction * 16;
            }
            var field = card.Fields.FirstOrDefault(f => f.IsPort && f.Bounds.Center.Y == socket.Position.Y);
            var width = field is null ? bounds.Width / 2 - 16 - (socket.Port.Type == "Vector2" || socket.Component ? 16 : 0) :
                socket.Port.IsOutput ? x - field.Bounds.Right - 2 : field.LabelBounds.Right - x - 2;
            if (field?.CompactPort is not null)
            {
                width = field.LabelBounds.Left - x - 2;
            }
            Label(context, socket.Label, x, socket.Position.Y, width,
                hoveredPort ? color : MutedBrush, 13, false, socket.Port.IsOutput);
        }
    }

    private void DrawCardBody(DrawingContext context, NodeCard card, bool dimCard)
    {
        var selected = card.Ids.Any(editor.Selected.Contains);
        var invalid = card.Ids.Any(editor.Inspection.InvalidNodes.Contains);
        var outline = invalid ? WarningBrush : selected ? HighlightBrush : EdgeBrush;
        var accent = card.Grouped ? HighlightBrush : Tint(card.Sockets.LastOrDefault()?.Port.Type);
        var bounds = card.Bounds;
        context.DrawRectangle(SurfaceBrush, null, bounds, 7, 7);
        var grip = new Rect(bounds.Left, bounds.Top, bounds.Width, NodeCard.HEADER);
        context.DrawRectangle(Header, null, new RoundedRect(grip, 7, 7, 0, 0));
        context.DrawRectangle(outline == EdgeBrush ? accent : outline, null,
            new Rect(bounds.Left + 10, bounds.Top + 8, 4, NodeCard.HEADER - 16), 2, 2);
        context.DrawRectangle(null, new Pen(outline, selected || invalid ? 2 : 1), bounds, 7, 7);
        Label(context, card.Title, bounds.Left + 22, grip.Center.Y, bounds.Width - 32, TextBrush, 14, true);
        foreach (var field in card.Fields)
        {
            var dimField = !dimCard && field.IsPort && connection?.IsActive((card.Members[0].Id, field.Key, false)) == false;
            using var fieldOpacity = dimField ? context.PushOpacity(DIMMED_OPACITY) : default;
            var area = field.Bounds;
            context.DrawRectangle(BackgroundBrush, new Pen(EdgeBrush, .8), area, 4, 4);
            if (field.CompactPort is not null)
            {
                Label(context, field.Label, field.LabelBounds.X + 2, area.Center.Y, 14, MutedBrush, 12);
            }
            var display = ReferenceEquals(field, numberField) && numberText is not null ? field.Format(numberText) : field.Display;
            var padding = field.CompactPort is not null ? 4 : 6;
            Label(context, display, area.X + padding, area.Center.Y, area.Width - (field.IsOperation ? 26 : 2 * padding - 1),
                field.IsPort ? NumbersBrush : TextBrush, 12);
            if (field.IsOperation)
            {
                var center = new Point(area.Right - 12, area.Center.Y);
                context.DrawLine(new Pen(MutedBrush, 1.5), center + new Vector(-4, -2), center + new Vector(0, 2));
                context.DrawLine(new Pen(MutedBrush, 1.5), center + new Vector(4, -2), center + new Vector(0, 2));
            }
        }
    }

    private static void Label(DrawingContext context, string value, double x, double centerY, double width,
        IBrush color, double size, bool bold = false, bool right = false)
    {
        Typeface font = new(FontFamily.Default, weight: bold ? FontWeight.SemiBold : FontWeight.Normal);
        using TextLayout layout = new(value, font, size, color, textWrapping: TextWrapping.NoWrap,
            textTrimming: TextTrimming.CharacterEllipsis, maxWidth: width);
        layout.Draw(context, new(right ? x - layout.Width : x, centerY - layout.Height / 2));
    }

    internal static IBrush Tint(string? type)
    {
        return type switch
        {
            "Audio" => WorkbenchTheme.Brush("WorkbenchPortAudio"),
            "Series" => SeriesBrush,
            "Notes" => NotesBrush,
            "Layer" => LayersBrush,
            "Material" => MaterialsBrush,
            "Number" => NumbersBrush,
            "Vector2" or "Vector3" or "Vector4" => VectorsBrush,
            "Missing" => WarningBrush,
            _ => MutedBrush
        };
    }

    private static StreamGeometry Curve(Point start, Point end)
    {
        var handle = new Vector(Math.Max(36, Math.Abs(end.X - start.X) * .45), 0);
        StreamGeometry geometry = new();
        using var path = geometry.Open();
        path.BeginFigure(start, false);
        path.CubicBezierTo(start + handle, end - handle, end);
        path.EndFigure(false);
        return geometry;
    }

    private Connection? WireAt(Point position)
    {
        var target = new Pen(TextBrush, 10 / Zoom);
        foreach (var wire in editor.Graph.Connections.Reverse())
        {
            var from = Scene.Socket(wire.From, wire.Output, true);
            var to = Scene.Socket(wire.To, wire.Input, false);
            if (from is not null && to is not null && Curve(from.Position, to.Position).StrokeContains(target, position))
            {
                return wire;
            }
        }
        return null;
    }
}
