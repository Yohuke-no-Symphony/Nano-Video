namespace NanoVideo.Desktop.Workbench;

internal sealed record LayoutNode
{
    public double Share { get; init; } = 1;
    public bool Vertical { get; init; }
    public LayoutNode[] Children { get; init; } = [];
    public WorkbenchPanel[] Tabs { get; init; } = [];
    public EditorTab[] Editors { get; init; } = [];
    public WorkbenchPanel? Selected { get; init; }

    public static LayoutNode Group(double share, params WorkbenchPanel[] tabs)
    {
        return new() { Share = share, Tabs = tabs, Selected = tabs.FirstOrDefault() };
    }

    public static LayoutNode Split(double share, bool vertical, params LayoutNode[] children)
    {
        return new() { Share = share, Vertical = vertical, Children = children };
    }

    internal IEnumerable<string> EditorIds => Editors.Select(tab => tab.Id).Concat(Children.SelectMany(node => node.EditorIds));

    internal LayoutNode? Resolve(IReadOnlyDictionary<string, WorkbenchTool> available)
    {
        if (Children.Length == 0)
        {
            var skipped = 0;
            var present = new List<EditorTab>();
            foreach (var tab in Editors.OrderBy(item => item.Index))
            {
                if (available.ContainsKey(tab.Id))
                {
                    present.Add(tab with { Index = tab.Index - skipped });
                }
                else
                {
                    skipped++;
                }
            }
            return Tabs.Length + present.Count == 0 ? null : this with { Editors = [.. present] };
        }
        var children = Children.Select(child => child.Resolve(available)).OfType<LayoutNode>().ToArray();
        return children.Length switch
        {
            0 => null,
            1 => children[0] with { Share = Share },
            _ => this with { Children = children }
        };
    }

    internal bool IsValid(HashSet<WorkbenchPanel> seen, HashSet<string> editorIds)
    {
        if (!double.IsFinite(Share) || Share <= 0 || Children is null || Tabs is null || Editors is null)
        {
            return false;
        }

        if (Tabs.Length + Editors.Length > 0)
        {
            return Children.Length == 0 && (Selected is null || Tabs.Contains(Selected.Value))
                && Editors.All(tab => tab is not null && !string.IsNullOrWhiteSpace(tab.Id)
                    && tab.Index >= 0 && tab.Index < Tabs.Length + Editors.Length && editorIds.Add(tab.Id))
                && Editors.Select(tab => tab.Index).Distinct().Count() == Editors.Length
                && Editors.Count(tab => tab.Active) <= (Selected is null ? 1 : 0)
                && Tabs.All(panel => Enum.IsDefined(panel) && seen.Add(panel));
        }

        return Selected is null && Children.All(node => node is not null && node.IsValid(seen, editorIds));
    }
}
