using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigStateGraph : RigMotionCanvas
{
    private const int ENTRY = -1;
    private const int ANY = -2;
    private const int EXIT = -3;

    private readonly HashSet<Guid> selected = [];
    private readonly List<(Point A, Point B, int[] Events)> segments = [];
    private RigState[]? indexedStates;
    private RigTransition[]? indexedTransitions;
    private Dictionary<Guid, int> stateIndices = [];
    private Dictionary<(Guid From, Guid To), int[]> transitionGroups = [];
    private Guid? machine;
    private Point press;
    private Point cursor;
    private int? moving;
    private (RigState[] States, int Source)? linking;
    private readonly List<(Point Center, int[] Events)> badges = [];
    private bool marquee;
    private bool followSize;
    private IPointer? pointer;

    public RigStateGraph()
    {
        LostFocus += (_, _) => CancelLink();
        ViewportPan.Attach(this, e =>
        {
            if (Model?.Layer is null || pointer is not null)
            {
                return null;
            }
            var initial = Offset;
            var start = e.GetPosition(this);
            return delta =>
            {
                followSize = false;
                cursor = start + delta;
                Editor.GraphX = initial.X + delta.X;
                Editor.GraphY = initial.Y + delta.Y;
                InvalidateVisual();
            };
        });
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
    private IEnumerable<int> Nodes => Enumerable.Range(EXIT, Layer.States.Length - EXIT);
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

    private RoundedRect Shape(int i, double padding = 0) => new(Box(i).Inflate(padding), (i < 0 ? 24 : 5) + padding);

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
        var layer = Layer;
        if (indexedStates != layer.States)
        {
            stateIndices = layer.States.Select((s, i) => (s.Id, i)).ToDictionary(p => p.Id, p => p.i);
            indexedStates = layer.States;
        }
        if (indexedTransitions != layer.Transitions)
        {
            transitionGroups = Enumerable.Range(0, layer.Transitions.Length)
                .GroupBy(i => (layer.Transitions[i].From, layer.Transitions[i].To))
                .ToDictionary(group => group.Key, group => group.ToArray());
            indexedTransitions = layer.Transitions;
        }
        var id = Editor.InMachine ? Editor.MachinePath[^1] : layer.Id;
        if (linking is { } link && (machine != id || link.States != Layer.States))
        {
            linking = null;
        }
        if (!Editor.IsState && !marquee)
        {
            selected.Clear();
            machine = id;
            return;
        }
        selected.RemoveWhere(x => !stateIndices.ContainsKey(x));
        if (id != machine || Editor.State is { } state && !selected.Contains(state.Id) && !marquee)
        {
            selected.Clear();
            machine = id;
            if (Editor.IsState && Editor.State is { } item)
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
        bool HasReverse(int from, int? to) => from >= 0 && to is >= 0 &&
            transitionGroups.ContainsKey((layer.States[to.Value].Id, layer.States[from].Id));
        DrawEdge(context, ENTRY, stateIndices[layer.InitialState], [], palette.Accent);
        var selectedEdge = Editor.SelectedEdgeIndex;
        foreach (var (pair, events) in transitionGroups)
        {
            var active = false;
            foreach (var index in events)
            {
                var id = layer.Transitions[index].Id;
                if (index == selectedEdge || id != Guid.Empty && id == live?.TransitionId)
                {
                    active = true;
                    break;
                }
            }
            var from = stateIndices.GetValueOrDefault(pair.From, ANY);
            var to = stateIndices.GetValueOrDefault(pair.To, EXIT);
            DrawEdge(context, from, to, events, active ? palette.Accent : palette.Muted, HasReverse(from, to));
        }
        int? target = null;
        if (linking is { } pending)
        {
            target = LinkTarget(pending.Source, World(cursor));
            DrawEdge(context, pending.Source, target, [], palette.Accent, HasReverse(pending.Source, target));
        }
        var viewport = new Rect(World(default), World(new(Bounds.Width, Bounds.Height)));
        foreach (var i in Nodes)
        {
            var shape = Shape(i);
            var box = shape.Rect;
            if (!viewport.Intersects(box.Inflate(2)))
            {
                continue;
            }
            var node = layer.States.ElementAtOrDefault(i);
            var active = node is not null && live?.Path.Contains(node.Id) == true;
            var source = node is not null && live?.FromPath.Contains(node.Id) == true;
            var chosen = node is not null && selected.Contains(node.Id) && !Editor.IsEdge;
            var title = i switch
            {
                ENTRY => UiLanguage.Get("RigAnimator.Entry"),
                ANY => UiLanguage.Get("RigAnimator.Any"),
                EXIT => UiLanguage.Get("Animator.Exit"),
                _ => node!.Name
            };
            var highlighted = i == target || i == linking?.Source;
            var outline = chosen || highlighted ? palette.Accent : palette.Border;
            context.DrawRectangle(chosen ? palette.Selection : palette.Surface, new Pen(outline, chosen || highlighted ? 2 : 1), shape);
            Label(context, box.Center - new Point(0, i < 0 ? 0 : 8), title, palette.Text, box.Width - 18);
            if (node is not null)
            {
                var detail = node.SubMachine is { } sub ? $"{UiLanguage.Get("Animator.Machine")}  ·  {sub.States.Length}" :
                    node.BlendTree is { } tree ? $"{UiLanguage.Get("Animator.Blend")} · {tree.Children.Length}" : $"{node.Speed:0.##}×";
                Label(context, box.Center + new Point(0, 9), detail, palette.Muted, 145, 10);
                if (active || source)
                {
                    var progress = source ? 1 - live!.TransitionWeight :
                        node.Loop ? live!.NormalizedTime % 1 : Math.Clamp(live!.NormalizedTime, 0, 1);
                    var start = box.BottomLeft + new Point(7, -5);
                    context.DrawLine(new Pen(palette.Border, 2), start, start + new Point(box.Width - 14, 0));
                    context.DrawLine(new Pen(palette.Accent, 2), start, start + new Point((box.Width - 14) * progress, 0));
                    context.DrawEllipse(palette.Accent, null, box.TopLeft + new Point(9, 9), 3, 3);
                }
            }
        }
        if (marquee)
        {
            context.DrawRectangle(null, new Pen(palette.Accent, 1 / Zoom), new Rect(World(press), World(cursor)).Normalize());
        }
    }

    private static double DistanceToBorder(RoundedRect shape, Point inside, Point direction)
    {
        // Use the painted outline, including capsule ends and the offset of reverse edges.
        var near = 0d;
        var far = shape.Rect.Width;
        while (far - near > .1)
        {
            var mid = (near + far) / 2;
            if (shape.ContainsExclusive(inside + direction * mid))
            {
                near = mid;
            }
            else
            {
                far = mid;
            }
        }
        return near;
    }

    private void DrawEdge(DrawingContext context, int from, int? to, int[] events, IBrush brush, bool reverse = false)
    {
        var a = Shape(from);
        var b = to is { } target ? Shape(target) : default;
        var pen = new Pen(brush, 1.6);
        var p = a.Rect.Center;
        var q = to.HasValue ? b.Rect.Center : World(cursor);
        if (from == to)
        {
            p = a.Rect.TopRight + new Point(-55, -18);
            q = a.Rect.TopRight + new Point(-16, -18);
            if (events.Length > 0)
            {
                segments.Add((p, new(p.X, a.Rect.Top), events));
                segments.Add((q, new(q.X, a.Rect.Top), events));
            }
            context.DrawLine(pen, p, new(p.X, a.Rect.Top));
            context.DrawLine(pen, q, new(q.X, a.Rect.Top));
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
            var offset = reverse ? normal * 6 : default;
            var start = DistanceToBorder(a, p + offset, d);
            var end = to.HasValue ? DistanceToBorder(b, q + offset, d * -1) : 0;
            length -= start + end;
            if (length < 1)
            {
                return;
            }
            p += offset + d * start;
            q += offset - d * end;
        }
        context.DrawLine(pen, p, q);
        var mid = (p + q) / 2;
        var size = Math.Min(1, length / 12);
        var tip = mid + d * (6 * size);
        context.DrawLine(pen, tip, mid + (normal * 5 - d * 3) * size);
        context.DrawLine(pen, tip, mid - (normal * 5 + d * 3) * size);
        if (events.Length > 0)
        {
            segments.Add((p, q, events));
        }
        if (events.Length > 1)
        {
            var badge = mid + normal * 18;
            badges.Add((badge, events));
            context.DrawEllipse(Palette.Surface, pen, badge, 10, 10);
            Label(context, badge, events.Length.ToString(), brush, 24, 10);
        }
    }

    private int? Hit(Point world)
    {
        for (var i = Layer.States.Length - 1; i >= EXIT; i--)
        {
            if (Shape(i, 1).ContainsExclusive(world))
            {
                return i;
            }
        }
        return null;
    }

    private int? LinkTarget(int source, Point world)
    {
        var hit = Hit(world);
        return hit >= 0 || hit == EXIT && source != ENTRY ? hit : null;
    }

    private void CancelLink()
    {
        if (linking is not null)
        {
            linking = null;
            InvalidateVisual();
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Model?.Layer is null || pointer is not null)
        {
            return;
        }
        Focus();
        Sync();
        press = cursor = e.GetPosition(this);
        var world = World(press);
        var buttons = e.GetCurrentPoint(this).Properties;
        e.Handled = true;
        if (linking is { } link)
        {
            CancelLink();
            if (buttons.IsLeftButtonPressed && LinkTarget(link.Source, world) is { } end)
            {
                if (link.Source == ENTRY)
                {
                    Editor.InitialStateIndex = end;
                }
                else
                {
                    Editor.Connect(link.Source == ANY ? Guid.Empty : Layer.States[link.Source].Id,
                        end == EXIT ? Guid.Empty : Layer.States[end].Id);
                }
            }
            return;
        }
        var hit = Hit(world);
        if (buttons.IsRightButtonPressed)
        {
            Menu(hit);
            return;
        }
        if (!buttons.IsLeftButtonPressed)
        {
            return;
        }
        if (hit is { } i)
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
            else
            {
                Editor.SelectLayer();
            }
            moving = i;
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
        if (e.Pointer != pointer && linking is null)
        {
            return;
        }
        cursor = e.GetPosition(this);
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
        else if (marquee)
        {
            if (press == cursor || selected.Count == 0)
            {
                selected.Clear();
                Editor.SelectLayer();
            }
            else
            {
                Editor.SelectNode(Chosen.First());
            }
        }
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        pointer = null;
        moving = null;
        marquee = false;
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

    internal IEnumerable<MenuItem> CreationItems(RigAnimatorViewModel vm, Func<RigState[]?> scope, Point? at = null)
    {
        MenuItem Create(bool blend, string key)
        {
            var item = WorkbenchMenu.Item(blend ? "RigAnimator" : "RigAnimation", UiLanguage.Get(key), () =>
            {
                if (Model is not { IsDisposed: false, Layer: { } current } || current.States != scope() || Editor.EditingBlend)
                {
                    return;
                }
                Editor.AddNode(blend, at is { } p ? new(p.X, p.Y) : null);
                if (at is null && !new Rect(World(default), World(new(Bounds.Width, Bounds.Height))).Contains(Box(Editor.StateIndex)))
                {
                    Fit();
                }
            }, at is null || vm.CanAddState);
            item.Name = key;
            UiLanguage.Bind(item, MenuItem.HeaderProperty, key);
            if (blend)
            {
                item.AttachedToVisualTree += (_, _) =>
                    ToolTip.SetTip(item, vm.NeedsBlendParameter ? UiLanguage.Get("Animator.FloatHint") : null);
            }
            return item;
        }
        yield return Create(false, "RigAnimator.AddState");
        yield return Create(true, "Animator.NewBlend");
    }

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
        if (hit is { } source && source != EXIT)
        {
            var states = Layer.States;
            Item("Transition", source == ENTRY ? "RigAnimator.ChooseEntry" : "RigAnimator.MakeTransition", () =>
            {
                Focus();
                linking = (states, source);
                InvalidateVisual();
            });
        }
        if (hit is >= 0)
        {
            var node = Layer.States[hit.Value];
            Item("Play", "RigAnimator.SetEntry", () => Editor.InitialStateIndex = hit.Value);
            if (node.BlendTree is not null)
            {
                Item("RigAnimator", "Animator.EditBlend", Editor.OpenNode);
            }
            else if (node.SubMachine is null)
            {
                Item("RigAnimator", "Animator.ConvertBlend", () =>
                {
                    if (Model is { IsDisposed: false, IsState: true } && Editor.State == node)
                    {
                        Editor.CreateBlend();
                    }
                }, Editor.CanEditAction);
            }
        }
        if (hit is null)
        {
            var states = Layer.States;
            foreach (var item in CreationItems(Editor, () => states, World(press)))
            {
                menu.Items.Add(item);
            }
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
                CancelLink();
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
