using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal sealed class TimelineSummary : UserControl
{
    private readonly TextBlock name = TransportBar.Text("");
    private readonly TextBlock range = TransportBar.Text("");
    private readonly StackPanel parents = new()
    {
        Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Spacing = 2
    };
    private VideoRange selection = new();
    private (Guid Id, string Name)[] path = [];
    private double available;

    internal event Action<Guid>? ReturnRequested;

    public TimelineSummary()
    {
        Content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
            Children = { parents, name, range }
        };
        name.MaxWidth = 125;
        range.MaxWidth = 210;
        AttachedToVisualTree += (_, _) =>
        {
            UiLanguage.Changed += Refresh;
            Refresh();
        };
        DetachedFromVisualTree += (_, _) => UiLanguage.Changed -= Refresh;
    }

    public void ShowProject(ProjectDocument document, CompositionVisit[]? ancestors = null)
    {
        selection = document.Range;
        name.Text = document.TimelineName;
        ToolTip.SetTip(name, name.Text);
        Refresh();
        var next = (ancestors ?? []).Select(visit =>
            document.Timelines.FirstOrDefault(item => item.Id == visit.TimelineId))
            .OfType<TimelineDocument>().Select(item => (item.Id, item.Name)).ToArray();
        if (available == MaxWidth && path.SequenceEqual(next))
        {
            return;
        }
        available = MaxWidth;
        path = next;
        parents.Children.Clear();
        parents.IsVisible = path.Length > 0;
        range.IsVisible = path.Length == 0;
        name.IsVisible = path.Length == 0 || available >= 110;
        name.MaxWidth = 125;
        if (path.Length == 0)
        {
            return;
        }
        if (available < (path.Length + 1) * 80)
        {
            var menu = new MenuFlyout();
            foreach (var item in path)
            {
                menu.Items.Add(WorkbenchMenu.Item("Scenes", item.Name, () => ReturnRequested?.Invoke(item.Id)));
            }
            var button = WorkbenchIcon.Button("More", "ParentComposition", () => { });
            button.Name = "CompositionParents";
            button.Flyout = menu;
            parents.Children.Add(button);
            name.MaxWidth = Math.Max(0, available - 42);
            return;
        }
        var width = Math.Min(125, (available - 10 - 22 * path.Length) / (path.Length + 1));
        name.MaxWidth = width;
        foreach (var item in path)
        {
            var label = TransportBar.Text(item.Name, TimelinePaint.Accent);
            label.MaxWidth = width;
            var button = new Button
            {
                Name = "CompositionParent", Tag = item.Id, Content = label, Classes = { "flat" },
                Height = 28, MinWidth = 0, Padding = new(2, 0)
            };
            button.Click += (_, _) => ReturnRequested?.Invoke(item.Id);
            AutomationProperties.SetName(button, item.Name);
            ToolTip.SetTip(button, item.Name);
            parents.Children.Add(button);
            parents.Children.Add(new WorkbenchIcon { Kind = "ChevronRight", Width = 12, Height = 12 });
        }
    }

    private void Refresh()
    {
        var mode = UiLanguage.Get(selection.RestartAnimation ? "ShortClip" : "Excerpt");
        var end = selection.End.HasValue ? TimelineRange.Format(selection.End.Value) : UiLanguage.Get("RangeEnd");
        range.Text = selection.Start == 0 && selection.End is null ? UiLanguage.Get("FullTrack") :
            $"{mode}  {TimelineRange.Format(selection.Start)} – {end}";
        ToolTip.SetTip(range, range.Text);
    }
}
