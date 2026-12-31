using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal sealed partial class AssetDependencyViewModel(AssetTreeViewModel tree, Action<Guid> locate) : ObservableObject
{
    private Guid? selection = tree.DetailRow?.Id;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTarget), nameof(DependenciesTitle), nameof(ReferencesTitle))]
    private AssetDependencyItem? target;

    [ObservableProperty]
    private int tabIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Empty))]
    private AssetDependencyItem[] rows = [];

    public bool HasTarget => Target is not null;
    public bool Empty => Rows.Length == 0;
    public string DependenciesTitle => UiLanguage.Format("AssetDependencies.Outgoing", Target?.Asset.Dependencies.Count ?? 0);
    public string ReferencesTitle => UiLanguage.Format("AssetDependencies.Incoming", Target?.Asset.ReferencedBy.Count ?? 0);
    internal string? ViewState => Target is null ? null : $"{Target.Asset.Id:N}:{TabIndex}";

    internal void Refresh()
    {
        // A pinned Inspector can open a different asset. Keep it across index rebuilds until the selection changes.
        var current = tree.DetailRow?.Id;
        var id = current == selection ? Target?.Asset.Id : current;
        selection = current;
        Show(id);
    }

    internal void Show(Guid? id, bool? showReferences = null)
    {
        var row = id is { } key && tree.Find(key) is { IsFolder: false } item ? item : null;
        var previous = Target?.Asset;
        if (row != previous)
        {
            Target = row is null ? null : Describe(row);
            if (row is not null && row.Id != previous?.Id)
            {
                showReferences ??= row.Dependencies.Count == 0 && row.ReferencedBy.Count > 0;
            }
        }
        if (showReferences is { } incoming && incoming != (TabIndex == 1))
        {
            TabIndex = incoming ? 1 : 0;
        }
        else if (row != previous)
        {
            RefreshRows();
        }
    }

    internal void Locate(AssetDependencyItem item)
    {
        if (tree.Find(item.Asset.Id) == item.Asset)
        {
            locate(item.Asset.Id);
        }
    }

    partial void OnTabIndexChanged(int value) => RefreshRows();

    private void RefreshRows()
    {
        Rows = Target is null ? [] : (TabIndex == 1 ? Target.Asset.ReferencedBy : Target.Asset.Dependencies)
            .Select(Describe).ToArray();
    }

    private AssetDependencyItem Describe(AssetTreeRow row) =>
        new(row, row.ParentId is { } id && tree.Find(id) is { } parent ? tree.PathOf(parent) : "");
}
