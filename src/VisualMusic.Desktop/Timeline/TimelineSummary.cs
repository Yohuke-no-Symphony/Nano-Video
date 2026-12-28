using Avalonia.Controls;
using Avalonia.Layout;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Workbench;

namespace VisualMusic.Desktop.Timeline;

internal sealed class TimelineSummary : UserControl
{
    private readonly TextBlock name = TransportBar.Text("");
    private readonly TextBlock range = TransportBar.Text("");
    private VideoRange selection = new();

    public TimelineSummary()
    {
        Content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10, VerticalAlignment = VerticalAlignment.Center,
            Children = { name, range }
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

    public void ShowProject(ProjectDocument document)
    {
        selection = document.Range;
        name.Text = document.TimelineName;
        ToolTip.SetTip(name, name.Text);
        Refresh();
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
