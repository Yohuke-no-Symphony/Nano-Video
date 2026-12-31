using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Rigs;

internal sealed class RigBlendGraph : RigMotionCanvas
{
    public static readonly StyledProperty<int> CountProperty =
        AvaloniaProperty.Register<RigBlendGraph, int>(nameof(Count));

    static RigBlendGraph()
    {
        AffectsMeasure<RigBlendGraph>(CountProperty);
    }

    public RigBlendGraph()
    {
        ViewportPan.AttachScroll(this);
    }

    public int Count
    {
        get => GetValue(CountProperty);
        set => SetValue(CountProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, Count * 68 + 16);

    private Rect Node(int index, int count)
    {
        var width = Math.Clamp((Bounds.Width - 56) * .42, 24, 168);
        var pitch = Math.Min(104, (Bounds.Height - 16) / Math.Max(1, count));
        var offset = index < 0 ? 0 : (index - (count - 1) * .5) * pitch;
        var gap = Math.Min(140, (Bounds.Width - width * 2) * .6);
        var x = Bounds.Width / 2 + (index < 0 ? -gap / 2 - width : gap / 2);
        return new(x, Bounds.Height / 2 + offset - 26, width, 52);
    }

    private int Hit(Point point)
    {
        var count = Model?.BlendCount ?? 0;
        for (var i = 0; i < count; i++)
        {
            if (Node(i, count).Contains(point))
            {
                return i;
            }
        }
        return -1;
    }

    protected override bool CanDropAction(Guid id, Point point) => Model?.CanDropChild(id, Hit(point)) == true;

    protected override void DropAction(Guid id, Point point) => Model?.DropChild(id, Hit(point));

    public override void Render(DrawingContext context)
    {
        var palette = Palette;
        context.FillRectangle(palette.Background, new(Bounds.Size));
        if (Model is not { EditingBlend: true, Blend: { } tree } vm)
        {
            return;
        }
        var count = tree.Children.Length;
        var root = Node(-1, count);
        var weights = vm.Weights;
        var border = new Pen(palette.Border);
        var accent = new Pen(palette.Accent, 2);
        var inactive = new Pen(palette.Muted);
        var start = new Point(root.Right, root.Center.Y);
        for (var i = 0; i < count; i++)
        {
            var child = tree.Children[i];
            var box = Node(i, count);
            var end = new Point(box.Left, box.Center.Y);
            var mid = (start.X + end.X) / 2;
            var edge = new StreamGeometry();
            using (var path = edge.Open())
            {
                path.BeginFigure(start, false);
                path.CubicBezierTo(new(mid, start.Y), new(mid, end.Y), end);
                path.EndFigure(false);
            }
            var weight = weights[i];
            context.DrawGeometry(null, weight > 0 ? accent : inactive, edge);
            var selected = i == vm.ChildIndex;
            context.DrawRectangle(selected ? palette.Selection : palette.Surface, selected ? accent : border, box, 5, 5);
            var name = vm.ChildName(child);
            Label(context, box.Center - new Point(0, 8), child.BlendTree is null ? name : name + "  ›", palette.Text, box.Width - 10);
            Label(context, box.Center + new Point(0, 9), $"{weight:P0}", weight > 0 ? palette.Accent : palette.Muted, box.Width - 10, 11);
            if (weight > 0)
            {
                var bar = new Point(box.X + 6, box.Bottom - 4);
                context.DrawLine(accent, bar, bar + new Point(Math.Min(weight, 1) * (box.Width - 12), 0));
            }
        }
        context.DrawRectangle(palette.Surface, border, root, 5, 5);
        Label(context, root.Center - new Point(0, 8), UiLanguage.Get("Animator.Blend"), palette.Text, root.Width - 10);
        Label(context, root.Center + new Point(0, 9), RigAnimatorViewModel.BlendLabel(tree.Mode), palette.Muted, root.Width - 10, 11);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (Model is not { EditingBlend: true, Blend: { } tree } vm)
        {
            return;
        }
        var point = e.GetCurrentPoint(this);
        if (!point.Properties.IsLeftButtonPressed && !point.Properties.IsRightButtonPressed)
        {
            return;
        }
        Focus();
        e.Handled = true;
        var index = Hit(point.Position);
        if (index >= 0)
        {
            vm.ChildIndex = index;
        }
        if (point.Properties.IsRightButtonPressed)
        {
            var menu = new ContextMenu();
            void Item(string icon, string title, Action action, bool enabled)
            {
                menu.Items.Add(WorkbenchMenu.Item(icon, title, () =>
                {
                    if (vm is { IsDisposed: false, EditingBlend: true } && ReferenceEquals(vm.Blend, tree) &&
                        (index < 0 || vm.ChildIndex == index))
                    {
                        action();
                    }
                }, enabled));
            }
            Item("RigAnimation", UiLanguage.Get("Animator.AddMotion"), vm.AddChild, vm.CanBlend);
            Item("RigAnimator", UiLanguage.Get("Animator.AddBlendChild"), vm.AddBlendChild, vm.CanBlend);
            if (index >= 0)
            {
                Item("RigAnimator", vm.ChildCommandLabel, vm.NestBlend, vm.ChildIsTree || vm.CanBlend);
                Item("Trash", UiLanguage.Get("Remove"), vm.RemoveChild, vm.CanRemoveChild);
            }
            menu.Open(this);
        }
        else if (index >= 0 && e.ClickCount == 2 && vm.ChildIsTree)
        {
            vm.NestBlend();
        }
    }
}
