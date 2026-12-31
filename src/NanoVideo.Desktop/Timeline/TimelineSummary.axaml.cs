using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Timeline;

internal sealed partial class TimelineSummary : UserControl
{
    private VideoRange selection = new();
    private (Guid Id, string Name)[] path = [];
    private double available;

    internal event Action<Guid>? ReturnRequested;

    public TimelineSummary()
    {
        InitializeComponent();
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
        TimelineName.Text = document.TimelineName;
        ToolTip.SetTip(TimelineName, TimelineName.Text);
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
        Parents.Children.Clear();
        Parents.IsVisible = path.Length > 0;
        RangeLabel.IsVisible = path.Length == 0;
        TimelineName.IsVisible = path.Length == 0 || available >= 110;
        TimelineName.MaxWidth = 125;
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
            Parents.Children.Add(button);
            TimelineName.MaxWidth = Math.Max(0, available - 42);
            return;
        }
        var width = Math.Min(125, (available - 10 - 22 * path.Length) / (path.Length + 1));
        TimelineName.MaxWidth = width;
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
            Parents.Children.Add(button);
            Parents.Children.Add(new WorkbenchIcon { Kind = "ChevronRight", Width = 12, Height = 12 });
        }
    }

    private void Refresh()
    {
        var mode = UiLanguage.Get(selection.RestartAnimation ? "ShortClip" : "Excerpt");
        var end = selection.End.HasValue ? TimelineRange.Format(selection.End.Value) : UiLanguage.Get("RangeEnd");
        RangeLabel.Text = selection.Start == 0 && selection.End is null ? UiLanguage.Get("FullTrack") :
            $"{mode}  {TimelineRange.Format(selection.Start)} – {end}";
        ToolTip.SetTip(RangeLabel, RangeLabel.Text);
    }
}
