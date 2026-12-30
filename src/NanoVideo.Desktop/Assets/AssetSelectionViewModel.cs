using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal partial class AssetSelectionViewModel : ObservableObject
{
    private readonly AssetChoice[] all;

    public AssetSelectionViewModel(AssetChoice[] choices, int current, IReadOnlyCollection<string>? allowedTypes = null)
    {
        // A field restricts the available choices before any user filter is applied.
        var candidates = choices.Where(item => allowedTypes is null || item.IsAction ||
            allowedTypes.Contains(item.Type, StringComparer.OrdinalIgnoreCase)).ToArray();
        var names = candidates.ToLookup(item => item.Name, StringComparer.CurrentCultureIgnoreCase);
        all = candidates.OrderBy(Group).Select(item => item with
        {
            ShortDetail = Shorten(item), IsCurrent = item.Index == current
        }).ToArray();
        Filters = [new(null, UiLanguage.Get("PickerAllTypes")), .. all.Where(item => !item.IsAction && item.Type.Length > 0)
            .DistinctBy(item => item.Type, StringComparer.OrdinalIgnoreCase)
            .Select(item => new AssetChoiceFilter(item.Type, TypeName(item)))];
        activeFilter = Filters[0];
        matches = Grouped(all);
        selected = matches.FirstOrDefault(item => item.IsCurrent) ?? matches.FirstOrDefault(item => item.Available);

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

    public AssetChoiceFilter[] Filters { get; }
    public bool ShowFilters => Filters.Length > 2;

    [ObservableProperty]
    private AssetChoiceFilter? activeFilter;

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

    partial void OnActiveFilterChanged(AssetChoiceFilter? value) => Filter();

    protected virtual bool Includes(AssetChoice item) => true;

    protected void Filter()
    {
        var terms = (Query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var types = terms.Where(IsType).Select(term => term[2..]).ToArray();
        var names = terms.Where(term => !IsType(term)).ToArray();
        var current = Selected;
        Matches = Grouped(all.Where(item => Includes(item) &&
            (ActiveFilter?.Type is not { } type || item.Type == type) &&
            (types.Length == 0 || !item.IsAction && types.Any(value =>
                item.Type.Equals(value, StringComparison.OrdinalIgnoreCase) || item.MatchesType?.Invoke(value) == true)) &&
            names.All(value => item.Name.Contains(value, StringComparison.CurrentCultureIgnoreCase) ||
                item.Path.Contains(value, StringComparison.CurrentCultureIgnoreCase))));
        Selected = Matches.FirstOrDefault(item => item.Index == current?.Index) ??
            Matches.FirstOrDefault(item => item.Available) ?? Matches.FirstOrDefault();

        static bool IsType(string term) => term.StartsWith("t:", StringComparison.OrdinalIgnoreCase);
    }

    private static int Group(AssetChoice item) => item.Kind switch
    {
        AssetChoiceKind.Builtin => 0,
        AssetChoiceKind.Reference => 1,
        _ => 2
    };

    private static AssetChoice[] Grouped(IEnumerable<AssetChoice> choices)
    {
        var groups = choices.GroupBy(Group).ToArray();
        List<AssetChoice> result = [];
        foreach (var group in groups)
        {
            var title = group.Key switch
            {
                0 => UiLanguage.Get("LibraryBuiltIn"),
                1 when groups.Length == 1 => null,
                1 => UiLanguage.Get("PickerResources"),
                _ => UiLanguage.Get("PickerActions")
            };
            foreach (var item in group)
            {
                result.Add(title is null ? item : item with { GroupTitle = title });
                title = null;
            }
        }
        return [.. result];
    }

    private static string TypeName(AssetChoice item)
    {
        if (item.Kind == AssetChoiceKind.Builtin)
        {
            return item.Name;
        }
        var key = item.Type switch
        {
            "Timeline" => "Timeline",
            "Graph" => "ProjectGraph",
            "Script" => "ProjectScript",
            "Shader" => "ProjectShader",
            "Include" => "ProjectInclude",
            "Material" => "ProjectMaterial",
            "TextStyle" => "ProjectTextStyle",
            "Font" => "ProjectFont",
            "Audio" => "AssetAudio",
            "Midi" => "AssetMidi",
            "Image" => "AssetImages",
            "Video" => "AssetVideos",
            "File" => "File",
            "Track" => "SequenceTrack",
            "Clip" => "SequenceClip",
            _ => null
        };
        return key is null ? item.Type : UiLanguage.Get(key);
    }
}
