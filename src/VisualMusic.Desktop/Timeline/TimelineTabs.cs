using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Workbench;

namespace VisualMusic.Desktop.Timeline;

internal sealed class TimelineTabs : UserControl
{
    private readonly StackPanel items = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    private readonly TextBlock range = TransportBar.Text("");
    private Guid current;
    private VideoRange clip = new();
    private (Guid, string)[] labels = [];

    public event Action<Guid>? Selected;
    public event Action? Create;
    public event Action? Duplicate;
    public event Action? Configure;

    public TimelineTabs()
    {
        Name = "TimelineTabs";
        var tabs = new ScrollViewer
        {
            Content = items, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        var controls = new StackPanel
        {
            Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 3,
            Children =
            {
                range,
                WorkbenchIcon.Button("Add", "新建时间轴", () => Create?.Invoke()),
                WorkbenchIcon.Button("Copy", "复制当前时间轴", () => Duplicate?.Invoke()),
                WorkbenchIcon.Button("Settings", "时间轴设置与选段", () => Configure?.Invoke())
            }
        };
        Grid.SetColumn(controls, 1);
        Content = new Grid
        {
            ColumnDefinitions = new("*,Auto"), Height = 30, Margin = new(5, 0),
            Children = { tabs, controls }
        };
        SizeChanged += (_, _) => range.IsVisible = Bounds.Width >= 450;
        AttachedToVisualTree += (_, _) =>
        {
            UiLanguage.Changed += RefreshRange;
            RefreshRange();
        };
        DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= RefreshRange;
    }

    private void RefreshRange()
    {
        var summary = UiLanguage.Get(clip.RestartAnimation ? "ShortClip" : "Excerpt");
        var end = clip.End.HasValue ? TimelineRange.Format(clip.End.Value) : UiLanguage.Get("RangeEnd");
        range.Text = clip.Start == 0 && clip.End is null ? UiLanguage.Get("FullTrack") :
            $"{summary}  {TimelineRange.Format(clip.Start)} – {end}";
    }

    public void ShowProject(ProjectDocument document)
    {
        clip = document.Range;
        RefreshRange();
        var next = document.Timelines.Select(t => (t.Id, t.Name)).ToArray();
        if (document.TimelineId == current && next.SequenceEqual(labels))
        {
            return;
        }
        labels = next;
        current = document.TimelineId;
        items.Children.Clear();
        foreach (var (id, name) in next)
        {
            var tab = new Button
            {
                Content = WorkbenchIcon.Caption("Timeline", name, localize: false), Padding = new(9, 2),
                Background = id == current ? Brush.Parse("#2A4441") : Brushes.Transparent,
                Foreground = Brush.Parse(id == current ? "#86E0CB" : "#BAC2C9"),
                Height = 26, MinHeight = 0, MaxWidth = 235, BorderThickness = new(0)
            };
            ToolTip.SetTip(tab, name + ".vmtimeline");
            tab.Click += (_, _) => Selected?.Invoke(id);
            items.Children.Add(tab);
            if (id == current)
            {
                tab.Loaded += (_, _) => tab.BringIntoView();
            }
        }
    }
}
