using static NanoVideo.Desktop.Workbench.WorkbenchPanel;
using static NanoVideo.Desktop.Workbench.LayoutNode;

namespace NanoVideo.Desktop.Workbench;

internal sealed record WorkbenchLayout(LayoutNode Main, DetachedLayout[] Floating)
{
    public static WorkbenchLayout Studio => new(
        Split(1, true,
            Split(.62, false,
                Group(.19, WorkbenchPanel.Assets, WorkbenchPanel.Library),
                Group(.60, Preview, WorkbenchPanel.Graph, Code),
                Group(.21, Properties, Effects)),
            Group(.38, WorkbenchPanel.Timeline)), []);

    public static WorkbenchLayout Programming => new(
        Split(1, false,
            Split(.58, true, Group(.63, Code, WorkbenchPanel.Graph), Group(.37, WorkbenchPanel.Timeline)),
            Split(.42, true, Group(.53, Preview), Group(.47, Properties, Effects, WorkbenchPanel.Assets, WorkbenchPanel.Library))), []);

    public static WorkbenchLayout Screening => new(
        Split(1, true, Group(.78, Preview), Group(.22, WorkbenchPanel.Timeline, WorkbenchPanel.Assets, Properties, Effects, WorkbenchPanel.Graph, Code, WorkbenchPanel.Library)), []);

    public bool IsValid()
    {
        var seen = new HashSet<WorkbenchPanel>();
        return Main is not null && Main.IsValid(seen) && Floating is not null
            && Floating.All(window => window is not null && window.IsValid(seen));
    }
}
