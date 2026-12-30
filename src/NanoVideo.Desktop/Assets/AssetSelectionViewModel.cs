using CommunityToolkit.Mvvm.ComponentModel;

namespace NanoVideo.Desktop.Assets;

internal partial class AssetSelectionViewModel : ObservableObject
{
    private readonly AssetChoice[] all;

    public AssetSelectionViewModel(AssetChoice[] choices, int current)
    {
        // Show just enough parent folders to distinguish otherwise identical file names.
        var names = choices.ToLookup(item => item.Name, StringComparer.CurrentCultureIgnoreCase);
        all = matches = choices.Select(item => item with
        {
            ShortDetail = Shorten(item), IsCurrent = item.Index == current
        }).ToArray();
        selected = all.FirstOrDefault(item => item.Index == current) ?? all.FirstOrDefault(item => item.Available);

        string Shorten(AssetChoice item)
        {
            if (!Path.IsPathRooted(item.Path))
            {
                return item.Detail;
            }
            var parts = item.Path.Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3)
            {
                return item.Detail;
            }
            var depth = 2;
            string suffix;
            do
            {
                suffix = Path.DirectorySeparatorChar + string.Join(Path.DirectorySeparatorChar, parts[^depth..]);
                depth++;
            }
            while (depth <= parts.Length && names[item.Name].Any(other => other.Index != item.Index &&
                other.Path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)));
            return (string.IsNullOrEmpty(item.Status) ? "" : item.Status + " · ") + "…" + suffix;
        }
    }

    [ObservableProperty]
    private string? query;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Empty))]
    private AssetChoice[] matches;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanChoose))]
    private AssetChoice? selected;

    public virtual bool CanChoose => Selected is { Available: true };
    public bool Empty => Matches.Length == 0;

    partial void OnQueryChanged(string? value) => Filter();

    protected virtual bool Includes(AssetChoice item) => true;

    protected void Filter()
    {
        var search = Query?.Trim() ?? "";
        var current = Selected;
        Matches = all.Where(item => Includes(item) && (search.Length == 0 ||
            item.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
            item.Path.Contains(search, StringComparison.CurrentCultureIgnoreCase))).ToArray();
        Selected = current is not null && Matches.Contains(current)
            ? current : Matches.FirstOrDefault(item => item.Available) ?? Matches.FirstOrDefault();
    }
}
