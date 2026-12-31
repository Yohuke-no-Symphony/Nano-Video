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
        var types = allowedTypes ?? all.Where(item => !item.IsAction).Select(item => item.Type).ToArray();
        var timeline = types.Any(type => type is "Track" or "Clip");
        var project = types.Any(type => type is not ("Track" or "Clip"));
        ShowSources = timeline && project;
        sourceIndex = timeline && (!project || all.Any(item => item.IsCurrent && item.OnTimeline)) ? 1 : 0;
        filters = SourceFilters();
        activeFilter = Filters[0];
        matches = Grouped(all.Where(InSource));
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

    public bool ShowSources { get; }

    [ObservableProperty]
    private int sourceIndex;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowFilters))]
    private AssetChoiceFilter[] filters;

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
    public bool Empty => Matches.All(item => item.IsAction);

    partial void OnQueryChanged(string? value) => Filter();

    partial void OnActiveFilterChanged(AssetChoiceFilter? value) => Filter();

    partial void OnSourceIndexChanged(int value)
    {
        Filters = SourceFilters();
        ActiveFilter = Filters[0];
        Filter();
    }

    private bool InSource(AssetChoice item) => item.IsAction || item.OnTimeline == (SourceIndex == 1);

    private AssetChoiceFilter[] SourceFilters() =>
        [new(null, UiLanguage.Get("PickerAllTypes")), .. all.Where(item => InSource(item) && !item.IsAction && item.Type.Length > 0)
            .DistinctBy(item => item.Type, StringComparer.OrdinalIgnoreCase)
            .Select(item => new AssetChoiceFilter(item.Type, TypeName(item)))];

    protected virtual bool Includes(AssetChoice item) => true;

    protected void Filter()
    {
        var terms = (Query ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var types = terms.Where(IsType).Select(term => term[2..]).ToArray();
        var names = terms.Where(term => !IsType(term)).ToArray();
        var current = Selected;
        Matches = Grouped(all.Where(item => InSource(item) && Includes(item) &&
            (ActiveFilter?.Type is not { } type || item.Type == type) &&
            (types.Length == 0 || !item.IsAction && types.Any(value =>
                item.Type.Equals(value, StringComparison.OrdinalIgnoreCase) || item.MatchesType?.Invoke(value) == true)) &&
            names.All(value => item.Name.Contains(value, StringComparison.CurrentCultureIgnoreCase) ||
                item.Path.Contains(value, StringComparison.CurrentCultureIgnoreCase))));
        Selected = Matches.FirstOrDefault(item => item.Index == current?.Index && !item.IsAction) ??
            Matches.FirstOrDefault(item => item.IsCurrent && !item.IsAction) ??
            Matches.FirstOrDefault(item => item.Available && !item.IsAction) ??
            Matches.FirstOrDefault(item => !item.IsAction);

        static bool IsType(string term) => term.StartsWith("t:", StringComparison.OrdinalIgnoreCase);
    }

    private static int Group(AssetChoice item) => item.Kind switch
    {
        AssetChoiceKind.Builtin => 0,
        AssetChoiceKind.Reference => 1,
        _ => 2
    };

    private AssetChoice[] Grouped(IEnumerable<AssetChoice> choices)
    {
        var groups = choices.GroupBy(Group).ToArray();
        List<AssetChoice> result = [];
        foreach (var group in groups)
        {
            var title = group.Key switch
            {
                0 => UiLanguage.Get("LibraryBuiltIn"),
                1 when groups.Length == 1 || ShowSources => null,
                1 when group.First().OnTimeline => UiLanguage.Get("PickerTimeline"),
                1 when group.First().Output is not null => UiLanguage.Get("MusicSources"),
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
