using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigStateGraph : RigMotionCanvas
{
    private readonly HashSet<Guid> selected = [];
    private readonly List<(Point A, Point B, int[] Events)> segments = [];
    private Guid? machine;
    private Point press;
    private Point cursor;
    private Point origin;
    private int? moving;
    private int? linking;
    private bool leftNode;
    private readonly List<(Point Center, int[] Events)> badges = [];
    private bool marquee;
    private bool pan;
    private bool followSize;
    private IPointer? pointer;
    public RigStateGraph()
    {
        SizeChanged += (_, _) =>
        {
            if (Model?.Layer is not null && Bounds.Width > 0 && Bounds.Height > 0 &&
                (followSize || Editor.GraphZoom == 1 && Offset == new Point(20, 20) &&
                (Bounds.Width < 390 || Bounds.Height < 270)))
            {
                Fit();
            }
        };
    }

    private RigAnimatorViewModel Editor => Model!;
    private RigAnimationLayer Layer => Editor.Layer!;
    private Point Offset => new(Editor.GraphX, Editor.GraphY);
    private double Zoom => Editor.GraphZoom;
    private Point World(Point point) => (point - Offset) / Zoom;
    private IEnumerable<int> Nodes => Enumerable.Range(-3, Layer.States.Length + 3);
    private IEnumerable<int> Chosen => Nodes.Where(i => i >= 0 && selected.Contains(Layer.States[i].Id));
    internal int EdgeCount => segments.Count;
    internal IReadOnlyCollection<Guid> Selected => selected;

    protected override void DropAction(Guid id, Point point)
    {
        var at = World(point);
        Editor.DropAction(id, new(at.X, at.Y));
    }

    private Vector2 Position(int index)
    {
        var point = RigAnimatorViewModel.NodePosition(Layer, index);
        if (moving is { } node && (index == node || node >= 0 && index >= 0 && selected.Contains(Layer.States[index].Id)))
        {
            var delta = (cursor - press) / Zoom;
            double Snap(double value) => Editor.SnapNodes ? 20 * Math.Round(value / 20) : value;
            return point + new Vector2(Snap(delta.X), Snap(delta.Y));
        }
        return point;
    }

    private Rect Box(int i)
    {
        var point = Position(i);
        return new(point.X, point.Y, i < 0 ? 124 : 160, 48);
    }

    public void Fit()
    {
        if (Model?.Layer is null)
        {
            return;
        }
        followSize = true;
        var area = Nodes.Select(Box).Aggregate((a, b) => a.Union(b)).Inflate(18);
        Editor.GraphZoom = Math.Clamp(Math.Min(Bounds.Width / area.Width, Bounds.Height / area.Height), .15, 1.2);
        Editor.GraphX = (Bounds.Width - area.Width * Zoom) / 2 - area.Left * Zoom;
        Editor.GraphY = (Bounds.Height - area.Height * Zoom) / 2 - area.Top * Zoom;
        InvalidateVisual();
    }

    private void Sync()
    {
        var id = Editor.InMachine ? Editor.MachinePath[^1] : Layer.Id;
        selected.RemoveWhere(x => !Layer.States.Any(s => s.Id == x));
        if (id != machine || Editor.State is { } state && !selected.Contains(state.Id) && !marquee)
        {
            selected.Clear();
            machine = id;
            if (!Editor.IsEdge && Editor.State is { } item)
            {
                selected.Add(item.Id);
            }
        }
    }

    public override void Render(DrawingContext context)
    {
        var palette = Palette;
        context.FillRectangle(palette.Background, new Rect(Bounds.Size));
        segments.Clear();
        badges.Clear();
        if (Model?.Layer is not { } layer)
        {
            return;
        }
        Sync();
        var grid = new Pen(palette.Border, .5);
        var step = Zoom * (Zoom < .6 ? 100 : 40);
        for (var x = Offset.X % step; x < Bounds.Width; x += step)
        {
            context.DrawLine(grid, new(x, 0), new(x, Bounds.Height));
        }
        for (var y = Offset.Y % step; y < Bounds.Height; y += step)
        {
            context.DrawLine(grid, new(0, y), new(Bounds.Width, y));
        }
        using var transform = context.PushTransform(Matrix.CreateScale(Zoom, Zoom) * Matrix.CreateTranslation(Offset.X, Offset.Y));
        var live = Editor.Live;
        var index = layer.States.Select((s, i) => (s.Id, i)).ToDictionary(p => p.Id, p => p.i);
        DrawEdge(context, -1, index[layer.InitialState], [], palette.Accent);
        foreach (var group in layer.Transitions.Select((t, i) => (t, i)).GroupBy(x => (x.t.From, x.t.To)))
        {
            var active = group.Any(x => x.t.Id != Guid.Empty && x.t.Id == live?.TransitionId ||
                Editor.IsEdge && Editor.TransitionIndex == x.i);
            DrawEdge(context, index.GetValueOrDefault(group.Key.From, -2), index.GetValueOrDefault(group.Key.To, -3),
                group.Select(x => x.i).ToArray(), active ? palette.Accent : palette.Muted);
        }
        if (linking is { } link)
        {
            context.DrawLine(new Pen(palette.Accent, 2), Box(link).Center, World(cursor));
        }
        foreach (var i in Nodes)
        {
            var box = Box(i);
            var node = layer.States.ElementAtOrDefault(i);
            var active = node is not null && live?.Path.Contains(node.Id) == true;
            var source = node is not null && live?.FromPath.Contains(node.Id) == true;
            var chosen = node is not null && selected.Contains(node.Id) && !Editor.IsEdge;
            var title = i switch
            {
                -1 => UiLanguage.Get("RigAnimator.Entry"),
                -2 => UiLanguage.Get("RigAnimator.Any"),
                -3 => UiLanguage.Get("Animator.Exit"),
                _ => node!.Name
            };
            var outline = active || source ? palette.Accent : chosen ? palette.Text : palette.Border;
            context.DrawRectangle(chosen ? palette.Selection : palette.Surface, new Pen(outline, active || chosen ? 2 : 1),
                box, i < 0 ? 24 : 5, i < 0 ? 24 : 5);
            Label(context, box.Center - new Point(0, i < 0 ? 0 : 8), title, palette.Text, box.Width - 18);
            if (node is not null)
            {
                var detail = node.SubMachine is { } sub ? $"{UiLanguage.Get("Animator.Machine")}  ·  {sub.States.Length}" :
                    node.BlendTree is { } tree ? $"Blend  ·  {tree.Mode}" : $"{node.Speed:0.##}×";
                Label(context, box.Center + new Point(0, 9), detail, palette.Muted, 145, 10);
                if (active || source)
                {
                    var progress = source ? 1 - live!.TransitionWeight :
                        node.Loop ? live!.NormalizedTime % 1 : Math.Clamp(live!.NormalizedTime, 0, 1);
                    context.DrawLine(new Pen(palette.Accent, 3), box.BottomLeft, box.BottomLeft + new Point(box.Width * progress, 0));
                }
            }
            if (i != -3)
            {
                context.DrawEllipse(palette.Accent, null, new(box.Right, box.Center.Y), 5, 5);
            }
        }
        if (marquee)
        {
            context.DrawRectangle(null, new Pen(palette.Accent, 1 / Zoom), new Rect(World(press), World(cursor)).Normalize());
        }
    }

    private void DrawEdge(DrawingContext context, int from, int to, int[] events, IBrush brush)
    {
        var a = Box(from);
        var b = Box(to);
        var pen = new Pen(brush, 1.6);
        var p = a.Center;
        var q = b.Center;
        if (from == to)
        {
            p = a.TopRight + new Point(-55, -18);
            q = a.TopRight + new Point(-16, -18);
            segments.Add((p, new(p.X, a.Top), events));
            segments.Add((q, new(q.X, a.Top), events));
            context.DrawLine(pen, p, new(p.X, a.Top));
            context.DrawLine(pen, q, new(q.X, a.Top));
        }
        var d = q - p;
        var length = Math.Sqrt(d.X * d.X + d.Y * d.Y);
        if (length < 1)
        {
            return;
        }
        d /= length;
        var normal = new Point(-d.Y, d.X);
        if (from != to)
        {
            double Cut(Rect r) => .5 * Math.Min(r.Width / Math.Abs(d.X), r.Height / Math.Abs(d.Y));
            var reverse = from >= 0 && to >= 0 && Layer.Transitions.Any(t =>
                t.From == Layer.States[to].Id && t.To == Layer.States[from].Id);
            var offset = reverse ? normal * 6 : default;
            p += d * Cut(a) + offset;
            q += offset - d * Cut(b);
        }
        context.DrawLine(pen, p, q);
        var mid = (p + q) / 2;
        var tip = mid + d * 6;
        context.DrawLine(pen, tip, mid - d * 3 + normal * 5);
        context.DrawLine(pen, tip, mid - d * 3 - normal * 5);
        if (events.Length > 0)
        {
            segments.Add((p, q, events));
        }
        if (events.Length > 1)
        {
            var badge = mid + normal * 12;
            badges.Add((badge, events));
            context.DrawEllipse(Palette.Surface, pen, badge, 10, 10);
            Label(context, badge, events.Length.ToString(), brush, 24, 10);
        }
    }

    private int? Hit(Point world) => Nodes.Reverse().Cast<int?>().FirstOrDefault(i => Box(i!.Value).Inflate(6).Contains(world));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Model?.Layer is null || pointer is not null)
        {
            return;
        }
        Focus();
        Sync();
        press = cursor = e.GetPosition(this);
        origin = Offset;
        var world = World(press);
        var hit = Hit(world);
        var buttons = e.GetCurrentPoint(this).Properties;
        e.Handled = true;
        if (buttons.IsRightButtonPressed)
        {
            Menu(hit);
            return;
        }
        if (buttons.IsMiddleButtonPressed || e.KeyModifiers.HasFlag(KeyModifiers.Alt))
        {
            followSize = false;
            pan = true;
        }
        else if (hit is { } i)
        {
            if (i != -3 && Math.Abs(world.X - Box(i).Right) < 12 && Math.Abs(world.Y - Box(i).Center.Y) <= 12)
            {
                linking = i;
                leftNode = false;
            }
            else
            {
                if (i >= 0)
                {
                    var id = Layer.States[i].Id;
                    if (!selected.Contains(id) && e.KeyModifiers == KeyModifiers.None)
                    {
                        selected.Clear();
                    }
                    selected.Add(id);
                    Editor.SelectNode(i);
                    if (e.ClickCount == 2)
                    {
                        Editor.OpenNode();
                        return;
                    }
                }
                moving = i;
            }
        }
        else
        {
            foreach (var (center, indices) in badges)
            {
                if (((Vector)(center - world)).Length <= 11)
                {
                    SelectOccurrence(indices);
                    return;
                }
            }
            foreach (var (a, b, events) in segments)
            {
                var d = b - a;
                var relative = world - a;
                var t = Math.Clamp((relative.X * d.X + relative.Y * d.Y) / (d.X * d.X + d.Y * d.Y), 0, 1);
                var gap = relative - d * t;
                if (gap.X * gap.X + gap.Y * gap.Y < 110)
                {
                    SelectOccurrence(events);
                    return;
                }
            }
            marquee = true;
        }
        pointer = e.Pointer;
        pointer.Capture(this);
        InvalidateVisual();
    }

    private void SelectOccurrence(int[] events)
    {
        var index = Array.IndexOf(events, Editor.TransitionIndex);
        Editor.SelectEdge(events[Editor.IsEdge ? (index + 1) % events.Length : 0]);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (e.Pointer != pointer)
        {
            return;
        }
        cursor = e.GetPosition(this);
        if (linking is { } start && !Box(start).Inflate(6).Contains(World(cursor)))
        {
            leftNode = true;
        }
        if (pan)
        {
            var next = origin + (cursor - press);
            Editor.GraphX = next.X;
            Editor.GraphY = next.Y;
        }
        if (marquee)
        {
            var area = new Rect(World(press), World(cursor)).Normalize();
            selected.Clear();
            selected.UnionWith(Nodes.Where(i => i >= 0 && area.Intersects(Box(i))).Select(i => Layer.States[i].Id));
        }
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        if (e.Pointer != pointer)
        {
            return;
        }
        cursor = e.GetPosition(this);
        if (moving is { } i && press != cursor)
        {
            followSize = false;
            Editor.MoveNodes(i < 0 ? new Dictionary<int, Vector2> { [i] = Position(i) } : Chosen.ToDictionary(n => n, Position));
        }
        else if (linking is { } start && ((Vector)(cursor - press)).Length >= 5 &&
            Hit(World(cursor)) is { } end && (end >= 0 || end == -3) && (start != end || leftNode))
        {
            if (start == -1 && end >= 0)
            {
                Editor.InitialStateIndex = end;
            }
            else if (start != -1)
            {
                Editor.Connect(start == -2 ? Guid.Empty : Layer.States[start].Id, end == -3 ? Guid.Empty : Layer.States[end].Id);
            }
        }
        else if (marquee && selected.Count > 0)
        {
            Editor.SelectNode(Chosen.First());
        }
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        pointer = null;
        moving = linking = null;
        pan = marquee = false;
        InvalidateVisual();
        base.OnPointerCaptureLost(e);
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        var point = e.GetPosition(this);
        followSize = false;
        var world = World(point);
        Editor.GraphZoom = Math.Clamp(Zoom * Math.Pow(1.12, e.Delta.Y), .15, 3);
        Editor.GraphX = point.X - world.X * Zoom;
        Editor.GraphY = point.Y - world.Y * Zoom;
        InvalidateVisual();
        e.Handled = true;
    }

    public void Group() => Editor.GroupNodes(selected);

    private void Menu(int? hit)
    {
        if (hit is >= 0)
        {
            if (!selected.Contains(Layer.States[hit.Value].Id))
            {
                selected.Clear();
                selected.Add(Layer.States[hit.Value].Id);
            }
            Editor.SelectNode(hit.Value);
        }
        var menu = new ContextMenu();
        void Item(string icon, string key, Action action, bool enabled = true) =>
            menu.Items.Add(WorkbenchMenu.Item(icon, UiLanguage.Get(key), action, enabled));
        Item("Plus", "RigAnimator.AddState", Editor.AddState, Editor.CanAddState);
        if (hit is >= 0)
        {
            Item("Play", "RigAnimator.Entry", () => Editor.InitialStateIndex = hit.Value);
            Item("Transition", "RigAnimator.AddTransition", Editor.AddTransition, Editor.CanRemoveState);
        }
        Item("Group", "Animator.Group", Group, selected.Count > 0);
        Item("MoveRange", "Animator.Align", () =>
        {
            var left = Chosen.Min(i => Position(i).X);
            Editor.MoveNodes(Chosen.ToDictionary(i => i, i => Position(i) with { X = left }));
        }, selected.Count > 1);
        Item("Copy", "StringTextFlyoutCopyText", () => Editor.CopyNodes(selected), selected.Count != 0);
        Item("Paste", "StringTextFlyoutPasteText", Editor.PasteNodes, Editor.CanPaste);
        Item("Trash", "Remove", Delete, Editor.IsEdge || selected.Count > 0 && selected.Count < Layer.States.Length);
        menu.Open(this);
    }

    private void Delete()
    {
        if (Editor.IsEdge)
        {
            Editor.RemoveTransition();
        }
        else
        {
            Editor.RemoveNodes(selected);
        }
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var command = (e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0;
        switch (e.Key)
        {
            case Key.C when command:
                Editor.CopyNodes(selected);
                break;
            case Key.V when command:
                Editor.PasteNodes();
                break;
            case Key.Z when command && e.KeyModifiers.HasFlag(KeyModifiers.Shift):
                Editor.Redo();
                break;
            case Key.Z when command:
                Editor.Undo();
                break;
            case Key.Back:
            case Key.Delete:
                Delete();
                break;
            case Key.Escape:
                pointer?.Capture(null);
                break;
            case Key.F:
                Fit();
                break;
            default:
                return;
        }
        e.Handled = true;
    }
}
