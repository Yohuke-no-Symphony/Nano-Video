using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Media.TextFormatting;
using NanoVideo.Core.Graph;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.NodeEditor;

internal sealed partial class GraphCanvas
{
    private const double DIMMED_OPACITY = .35;
    private static readonly ImmutableSolidColorBrush background = new(0xFF191B1E);
    private static readonly ImmutableSolidColorBrush grid = new(0xFF363A3D);
    private static readonly ImmutableSolidColorBrush surface = new(0xFF24272B);
    private static readonly ImmutableSolidColorBrush header = new(0xFF303337);
    private static readonly ImmutableSolidColorBrush edge = new(0xFF50555B);
    private static readonly ImmutableSolidColorBrush text = new(0xFFE6E9EB);
    private static readonly ImmutableSolidColorBrush muted = new(0xFFBAC2C6);
    private static readonly ImmutableSolidColorBrush highlight = new(0xFF73D8C1);
    private static readonly ImmutableSolidColorBrush warning = new(0xFFFF827E);
    private static readonly ImmutableSolidColorBrush boxSelection = new(0x2273D8C1);
    private static readonly ImmutableSolidColorBrush groupShade = new(0x15258B85);
    private static readonly ImmutableSolidColorBrush vectors = new(0xFF9DDF8A);
    private static readonly ImmutableSolidColorBrush numbers = new(0xFFF3BA76);
    private static readonly ImmutableSolidColorBrush series = new(0xFFA79BF6);
    private static readonly ImmutableSolidColorBrush notes = new(0xFFF3A2BB);
    private static readonly ImmutableSolidColorBrush layers = new(0xFF80BEF8);
    private static readonly ImmutableSolidColorBrush materials = new(0xFFDBA4EC);

    public override void Render(DrawingContext context)
    {
        var visible = new Rect(Bounds.Size);
        context.DrawRectangle(background, null, visible);
        using var clipping = context.PushClip(visible);
        var pitch = 24 * Zoom;
        while (pitch < 13)
        {
            pitch *= 2;
        }

        for (var x = pan.X % pitch; x < visible.Width; x += pitch)
        {
            for (var y = pan.Y % pitch; y < visible.Height; y += pitch)
            {
                context.DrawEllipse(grid, null, new Point(x, y), .85, .85);
            }
        }

        using var viewport = context.PushTransform(Matrix.CreateScale(Zoom, Zoom) * Matrix.CreateTranslation(pan));
        var world = new Rect(ToWorld(visible.TopLeft), ToWorld(visible.BottomRight));

        foreach (var group in Scene.Expanded)
        {
            var area = GraphScene.GroupBounds(group.Select(card => card.Bounds.Translate(Offset(card.Members[0].Id))));
            context.DrawRectangle(groupShade, new Pen(highlight, 1), area, 9, 9);
            Label(context, group[0].Members[0].GroupName ?? UiLanguage.Get("NodeGroup"), area.Left + 14, area.Top + 16,
                area.Width - 28, highlight, 13);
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
            var color = invalid ? warning : selected ? text : Tint(from.Port.Type);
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
            context.DrawGeometry(null, new Pen(valid ? Tint(source.Port.Type) : warning, 3), path);
        }

        if (gesture == GraphGesture.Marquee)
        {
            context.DrawRectangle(boxSelection, new Pen(highlight, 1 / Zoom), Marquee);
        }
    }

    private void DrawCard(DrawingContext context, NodeCard card)
    {
        var bounds = card.Bounds;
        var dimCard = connection is not null && !card.Sockets.Any(socket => connection.IsActive(socket.Key));
        if (dimCard)
        {
            context.DrawRectangle(background, null, bounds, 7, 7);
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
                context.DrawEllipse(background, null, socket.Position, radius, radius);
            }
            using var portOpacity = dimPort ? context.PushOpacity(DIMMED_OPACITY) : default;
            var color = Tint(socket.Port.Type);
            context.DrawEllipse(color, new Pen(hoveredPort ? text : background, 1.5), socket.Position, radius, radius);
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
                hoveredPort ? color : muted, 13, false, socket.Port.IsOutput);
        }
    }

    private void DrawCardBody(DrawingContext context, NodeCard card, bool dimCard)
    {
        var selected = card.Ids.Any(editor.Selected.Contains);
        var invalid = card.Ids.Any(editor.Inspection.InvalidNodes.Contains);
        var outline = invalid ? warning : selected ? highlight : edge;
        var accent = card.Grouped ? highlight : Tint(card.Sockets.LastOrDefault()?.Port.Type);
        var bounds = card.Bounds;
        context.DrawRectangle(surface, null, bounds, 7, 7);
        var grip = new Rect(bounds.Left, bounds.Top, bounds.Width, NodeCard.HEADER);
        context.DrawRectangle(header, null, new RoundedRect(grip, 7, 7, 0, 0));
        context.DrawRectangle(outline == edge ? accent : outline, null,
            new Rect(bounds.Left + 10, bounds.Top + 8, 4, NodeCard.HEADER - 16), 2, 2);
        context.DrawRectangle(null, new Pen(outline, selected || invalid ? 2 : 1), bounds, 7, 7);
        Label(context, card.Title, bounds.Left + 22, grip.Center.Y, bounds.Width - 32, text, 14, true);
        foreach (var field in card.Fields)
        {
            var dimField = !dimCard && field.IsPort && connection?.IsActive((card.Members[0].Id, field.Key, false)) == false;
            using var fieldOpacity = dimField ? context.PushOpacity(DIMMED_OPACITY) : default;
            var area = field.Bounds;
            context.DrawRectangle(background, new Pen(edge, .8), area, 4, 4);
            if (field.CompactPort is not null)
            {
                Label(context, field.Label, field.LabelBounds.X + 2, area.Center.Y, 14, muted, 12);
            }
            var display = ReferenceEquals(field, numberField) && numberText is not null ? field.Format(numberText) : field.Display;
            var padding = field.CompactPort is not null ? 4 : 6;
            Label(context, display, area.X + padding, area.Center.Y, area.Width - (field.IsOperation ? 26 : 2 * padding - 1),
                field.IsPort ? numbers : text, 12);
            if (field.IsOperation)
            {
                var center = new Point(area.Right - 12, area.Center.Y);
                context.DrawLine(new Pen(muted, 1.5), center + new Vector(-4, -2), center + new Vector(0, 2));
                context.DrawLine(new Pen(muted, 1.5), center + new Vector(4, -2), center + new Vector(0, 2));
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
            "Audio" => highlight,
            "Series" => series,
            "Notes" => notes,
            "Layer" => layers,
            "Material" => materials,
            "Number" => numbers,
            "Vector2" => vectors,
            "Missing" => warning,
            _ => muted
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
        var target = new Pen(text, 10 / Zoom);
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
