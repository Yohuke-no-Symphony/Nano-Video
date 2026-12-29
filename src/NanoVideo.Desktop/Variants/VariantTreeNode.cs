using NanoVideo.Application.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Variants;

internal sealed class VariantTreeNode(string name, string icon)
{
    public string Name { get; } = name;
    public string Icon { get; } = icon;
    public List<VariantTreeNode> Children { get; } = [];
    public VariantChange? Change { get; init; }
    public VariantConflict? Conflict { get; init; }
    public string Path { get; init; } = name;
    public bool Warning => Conflict is not null;
    public bool Resolved => Change is { Automatic: false, Conflict: false };
    public string Status { get; init; } = "";
    public string Hint => Status.Length == 0 ? Name : $"{Path} · {Status}";
    public string Base { get; init; } = "";
    public string Local { get; init; } = "";
    public string Source { get; init; } = "";
    public bool NeedsChoice => Conflict is not null and not { Kind: VariantConflictKind.MissingSource };
    public bool CanRebind => Conflict is { Kind: VariantConflictKind.Removed, Targets.Length: > 0 };
    public bool Position => Conflict?.Kind is VariantConflictKind.Anchor or VariantConflictKind.RenderScope;
    public bool CanPlace => Position && Conflict!.Targets.Length > 0;
    public bool Retain => Position || Conflict?.Kind is VariantConflictKind.Removed or VariantConflictKind.Type or VariantConflictKind.Reference
        && Conflict.Local is not null;
    public string Accept => UiLanguage.Get(Position ? "VariantRemoveLocal" : "VariantAccept");
}
