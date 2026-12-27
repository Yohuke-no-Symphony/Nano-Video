namespace VisualMusic.Desktop.Workbench;

internal sealed record LayoutNode
{
    public double Share { get; init; } = 1;
    public bool Vertical { get; init; }
    public LayoutNode[] Children { get; init; } = [];
    public WorkbenchPanel[] Tabs { get; init; } = [];
    public WorkbenchPanel? Selected { get; init; }

    public static LayoutNode Group(double share, params WorkbenchPanel[] tabs)
    {
        return new() { Share = share, Tabs = tabs, Selected = tabs.FirstOrDefault() };
    }

    public static LayoutNode Split(double share, bool vertical, params LayoutNode[] children)
    {
        return new() { Share = share, Vertical = vertical, Children = children };
    }

    internal bool IsValid(HashSet<WorkbenchPanel> seen)
    {
        if (!double.IsFinite(Share) || Share <= 0 || Children is null || Tabs is null)
        {
            return false;
        }

        if (Tabs.Length > 0)
        {
            return Children.Length == 0 && (Selected is null || Tabs.Contains(Selected.Value))
                && Tabs.All(panel => Enum.IsDefined(panel) && seen.Add(panel));
        }

        return Selected is null && Children.All(node => node is not null && node.IsValid(seen));
    }
}
