using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Playback;
using static VisualMusic.Desktop.Workbench.WorkbenchIcon;

namespace VisualMusic.Desktop.Timeline;

internal sealed class TimelinePanel : UserControl
{
    private static readonly IBrush surface = Brush.Parse("#242629");
    private readonly StackPanel rows = new() { Spacing = 1 };
    private readonly List<Control> strips = [];
    private readonly PlaybackViewModel model;
    private readonly TimelineRuler ruler;
    private readonly TimelineCursor cursor;
    private readonly TextBlock count = TransportBar.Text("轨道");
    private readonly Control empty;
    private readonly ScrollViewer scroller;
    private const int HEADER_WIDTH = 168;

    public TimelineTabs Tabs { get; } = new() { IsVisible = false };

    public TimelinePanel(PlaybackViewModel model)
    {
        this.model = model;
        DataContext = model;
        ruler = new(model) { Name = "TimelineRuler", Height = 23, ClipToBounds = true };
        cursor = new(model) { Name = "Playhead", IsHitTestVisible = false, ClipToBounds = true };
        ToolTip.SetTip(ruler, "拖动定位，按住 Ctrl 或 ⌘ 滚动缩放");
        var import = Button("Add", "导入素材", model.Import);
        var scenes = Button("Scenes", "场景与镜头", model.Scenes);
        var fit = Button("Fit", "显示完整时间线", model.Fit);
        var zoomIn = Button("ZoomIn", "放大时间线", () => model.Zoom(2));
        var zoomOut = Button("ZoomOut", "缩小时间线", () => model.Zoom(.5));
        zoomIn.Name = "TimelineZoomIn";
        var divider = new Border { Width = 1, Height = 16, Background = Brush.Parse("#42474B"), Margin = new(5, 0) };
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 1,
            Children = { import, scenes, divider, zoomOut, zoomIn, fit }
        };
        var toolbar = new TransportBar(model, false, controls);
        count.Margin = new(1, 0);
        var times = Row(count, ruler, 23);
        scroller = new()
        {
            Content = rows, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var prompt = new Button
        {
            Content = Caption("Add", "导入音频或谱面"), Command = import.Command, Padding = new(8, 2),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
        };
        empty = new Border { Child = prompt };
        var panel = new Grid
        {
            RowDefinitions = new("Auto,Auto,*"), Background = Brush.Parse("#1B1D20"),
            ClipToBounds = true, Children = { toolbar, times, scroller, empty, cursor }
        };
        Grid.SetRow(times, 1);
        Grid.SetRow(scroller, 2);
        Grid.SetRow(empty, 2);
        Grid.SetRow(cursor, 1);
        Grid.SetRowSpan(cursor, 2);
        cursor.Margin = new(HEADER_WIDTH, 0, 0, 0);
        Grid.SetRow(panel, 1);
        Content = new Grid { RowDefinitions = new("Auto,*"), Children = { Tabs, panel } };

        void Layout()
        {
            Tabs.IsVisible = model.HasTimeline && Bounds.Height >= 135;
            var compact = !empty.IsVisible && Bounds.Height < 92;
            times.IsVisible = !empty.IsVisible;
            times.Height = compact ? 28 : 23;
            count.IsVisible = !compact;
            toolbar.Height = compact ? 28 : 34;
            toolbar.Width = compact ? HEADER_WIDTH : double.NaN;
            toolbar.HorizontalAlignment = compact ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            toolbar.ZIndex = 2;
            Grid.SetRow(toolbar, compact ? 1 : 0);
            import.IsVisible = divider.IsVisible = zoomIn.IsVisible = zoomOut.IsVisible = fit.IsVisible =
                !compact && Bounds.Width >= 216;
        }
        SizeChanged += (_, _) => Layout();
        empty.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty)
            {
                Layout();
            }
        };
        Layout();

        void UpdateRange()
        {
            fit.IsEnabled = zoomOut.IsEnabled = model.Range.Duration > model.Range.Span;
            zoomIn.IsEnabled = model.Range.Span > 1;
            ruler.InvalidateVisual();
            cursor.InvalidateVisual();
            foreach (var strip in strips)
            {
                strip.InvalidateVisual();
            }
        }
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.HasTimeline))
            {
                Layout();
            }
            if (e.PropertyName == nameof(model.Range))
            {
                UpdateRange();
            }
            else if (e.PropertyName == nameof(model.Position))
            {
                cursor.InvalidateVisual();
            }
        };
        rows.SizeChanged += (_, _) =>
        {
            var gap = Math.Max(0, scroller.Bounds.Width - rows.Bounds.Width);
            cursor.Margin = new(HEADER_WIDTH, 0, gap, 0);
            times.Margin = new(0, 0, gap, 0);
        };
        scroller.AddHandler(PointerWheelChangedEvent, Navigate, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        times.PointerWheelChanged += Navigate;
        UpdateRange();
        Clear();
    }

    public void Clear()
    {
        strips.Clear();
        rows.Children.Clear();
        count.Text = "轨道";
        empty.IsVisible = true;
        scroller.IsVisible = false;
    }

    public void SetTracks(int tracks, SceneDefinition[] scenes)
    {
        Clear();
        count.Text = tracks == 0 ? "轨道" : $"轨道   {tracks}";
        if (scenes.Length > 0 && model.Range.Duration > 0)
        {
            AddTrack(Caption("Scenes", "场景"), new SceneStrip(model, scenes)
            {
                Cursor = new(StandardCursorType.Hand)
            }, 23);
        }
    }

    public void AddTrack(Control header, Control content, double height)
    {
        strips.Add(content);
        rows.Children.Add(Row(header, content, height));
        scroller.IsVisible = true;
        empty.IsVisible = false;
    }

    private static Grid Row(Control header, Control content, double height)
    {
        var title = new Border { Child = header, Background = surface, Padding = new(9, 0, 6, 0) };
        content.ClipToBounds = true;
        Grid.SetColumn(content, 1);
        return new()
        {
            ColumnDefinitions = new($"{HEADER_WIDTH},*"), Height = height, ClipToBounds = true, Background = Brush.Parse("#181A1D"),
            Children = { title, content }
        };
    }

    private void Navigate(object? sender, PointerWheelEventArgs e)
    {
        var delta = e.Delta.Y != 0 ? e.Delta.Y : e.Delta.X;
        if ((e.KeyModifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            var x = e.GetPosition(ruler).X / Math.Max(1, ruler.Bounds.Width);
            model.Zoom(delta > 0 ? 1.4 : 1 / 1.4, model.Range.At(x));
            e.Handled = true;
        }
        else if ((e.KeyModifiers.HasFlag(KeyModifiers.Shift) || e.Delta.X != 0) && model.Range.Span < model.Range.Duration)
        {
            model.Range = model.Range.Pan(-delta * model.Range.Span * .1);
            e.Handled = true;
        }
    }
}
