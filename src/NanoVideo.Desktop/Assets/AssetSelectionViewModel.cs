using CommunityToolkit.Mvvm.ComponentModel;

namespace NanoVideo.Desktop.Assets;

internal sealed partial class AssetSelectionViewModel : ObservableObject
{
    private readonly AssetChoice[] all;

    public AssetSelectionViewModel(AssetChoice[] choices, int current)
    {
        // Show just enough parent folders to distinguish otherwise identical file names.
        var names = choices.ToLookup(item => item.Name, StringComparer.CurrentCultureIgnoreCase);
        all = matches = choices.Select(item => item with
        {
            ShortDetail = Shorten(item)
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

    public bool CanChoose => Selected is { Available: true };
    public bool Empty => Matches.Length == 0;

    partial void OnQueryChanged(string? value)
    {
        var search = value?.Trim() ?? "";
        var current = Selected;
        Matches = search.Length == 0 ? all : all.Where(item =>
            item.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
            item.Path.Contains(search, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        Selected = current is not null && Matches.Contains(current)
            ? current : Matches.FirstOrDefault(item => item.Available) ?? Matches.FirstOrDefault();
    }
}
