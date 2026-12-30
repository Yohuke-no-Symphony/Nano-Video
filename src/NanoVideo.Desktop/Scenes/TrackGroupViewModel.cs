using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Scenes;

internal sealed partial class TrackGroupViewModel : ObservableObject
{
    private readonly NoteGroupScheme original;
    private readonly ProjectAsset[] assets;
    private readonly Func<ProjectAsset, CancellationToken, Task<(string[] Names, string[] Keys)>> read;
    private readonly Dictionary<Guid, NoteGroupAssignment> assignments;
    private readonly HashSet<Guid> loaded = [];
    private readonly HashSet<Guid> review = [];
    private readonly HashSet<Guid> changed = [];
    private TrackGroupRow[] rows = [];
    private NoteGroupAssignment? current;
    private CancellationTokenSource? pending;

    public TrackGroupViewModel(NoteGroupScheme scheme, ProjectAsset[] sources,
        Func<ProjectAsset, CancellationToken, Task<(string[] Names, string[] Keys)>> read)
    {
        original = scheme;
        schemeName = scheme.Name;
        assets = sources;
        this.read = read;
        assignments = scheme.Assignments.ToDictionary(a => a.AssetId);
        foreach (var group in scheme.Groups)
        {
            Append(group);
        }
        selectedGroup = Groups.FirstOrDefault();
        var repeated = assets.GroupBy(a => a.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        Sources = assets.Select(a => repeated.Contains(a.Name) ? $"{a.Name} · {a.Path}" : a.Name).ToArray();
        if (sources.Length == 1)
        {
            SourceIndex = 0;
        }
    }

    public event Action<NoteGroupScheme?>? CloseRequested;
    public ObservableCollection<NoteGroupDraft> Groups { get; } = [];
    public string[] Sources { get; }
    public bool HasSources => Sources.Length > 0;
    public bool HasGroup => SelectedGroup is not null;
    public string Count => UiLanguage.Format("TrackGroupCount", Visible.Length, rows.Length);
    public bool Empty => Visible.Length == 0;
    public string EmptyText => UiLanguage.Get(!HasSources ? "GroupNoSource"
        : SourceIndex < 0 ? "GroupChooseSource"
        : Reading ? "Tasks.ReadScore"
        : rows.Length == 0 ? "TrackGroupEmpty" : "TrackGroupNoMatches");

    [ObservableProperty]
    private string schemeName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGroup))]
    private NoteGroupDraft? selectedGroup;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private int sourceIndex = -1;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private bool reading;

    [ObservableProperty]
    private string? error;

    [ObservableProperty]
    private bool needsReview;

    [ObservableProperty]
    private string? search;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Count))]
    [NotifyPropertyChangedFor(nameof(Empty))]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private TrackGroupRow[] visible = [];

    partial void OnSourceIndexChanged(int value)
    {
        StopReading();
        current = null;
        NeedsReview = false;
        Error = null;
        RefreshRows();
        if (value >= 0 && value < assets.Length)
        {
            _ = LoadAsync(assets[value]);
        }
    }

    internal void StopReading()
    {
        pending?.Cancel();
        pending = null;
        Reading = false;
    }

    private async Task LoadAsync(ProjectAsset asset)
    {
        using var request = new CancellationTokenSource();
        pending = request;
        Reading = true;
        try
        {
            if (!loaded.Contains(asset.Id))
            {
                var (names, keys) = await read(asset, request.Token);
                request.Token.ThrowIfCancellationRequested();
                var previous = assignments.GetValueOrDefault(asset.Id);
                if (previous?.NeedsReview(names, keys) == true)
                {
                    review.Add(asset.Id);
                }
                var ids = previous?.Remap(names, keys) ?? new Guid?[names.Length];
                assignments[asset.Id] = new(asset.Id, names, ids) { TrackKeys = keys };
                loaded.Add(asset.Id);
            }
            current = assignments[asset.Id];
            NeedsReview = review.Contains(asset.Id);
            RefreshRows();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception error)
        {
            if (!request.IsCancellationRequested)
            {
                Error = error.Message;
            }
        }
        finally
        {
            if (pending == request)
            {
                pending = null;
                Reading = false;
            }
        }
    }

    private void Append(NoteGroupDefinition definition)
    {
        var group = new NoteGroupDraft(definition);
        group.PropertyChanged += GroupChanged;
        Groups.Add(group);
    }

    private void GroupChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(NoteGroupDraft.Name) or nameof(NoteGroupDraft.Keywords))
        {
            RefreshRows();
        }
    }

    [RelayCommand]
    private void Add()
    {
        var index = Groups.Count + 1;
        string name;
        do
        {
            name = UiLanguage.Format("GroupNewName", index++);
        }
        while (Groups.Any(g => g.Name == name));
        Append(new(Guid.NewGuid(), name));
        SelectedGroup = Groups[^1];
        RefreshRows();
    }

    [RelayCommand]
    private void Remove()
    {
        if (SelectedGroup is not { } group)
        {
            return;
        }
        var index = Groups.IndexOf(group);
        group.PropertyChanged -= GroupChanged;
        Groups.RemoveAt(index);
        SelectedGroup = Groups.Count == 0 ? null : Groups[Math.Min(index, Groups.Count - 1)];
        RefreshRows();
    }

    [RelayCommand]
    private void Up() => Move(-1);

    [RelayCommand]
    private void Down() => Move(1);

    private void Move(int step)
    {
        if (SelectedGroup is not { } group)
        {
            return;
        }
        var index = Groups.IndexOf(group);
        if (index + step >= 0 && index + step < Groups.Count)
        {
            Groups.Move(index, index + step);
            SelectedGroup = group;
            RefreshRows();
        }
    }

    private void RefreshRows()
    {
        rows = current is null ? [] : BuildRows(current);
        OnSearchChanged(Search);
    }

    private TrackGroupRow[] BuildRows(NoteGroupAssignment source)
    {
        var groups = Groups.Select(g => g.Read(false)).ToArray();
        var automatic = (original with { Groups = groups, Assignments = [] }).Resolve(source.AssetId, source.TrackNames);
        var indexes = groups.Select((group, index) => (group.Id, Index: index + 1)).ToDictionary(pair => pair.Id, pair => pair.Index);
        var labels = new Dictionary<int, string[]>();
        var result = new TrackGroupRow[source.TrackNames.Length];
        for (var index = 0; index < result.Length; index++)
        {
            var number = index;
            var match = indexes.GetValueOrDefault(automatic[index] ?? Guid.Empty);
            if (!labels.TryGetValue(match, out var choices))
            {
                var label = match == 0 ? UiLanguage.Get("GroupUnmatched")
                    : UiLanguage.Format("TrackGroupAuto", groups[match - 1].Name);
                choices = [label, .. groups.Select(g => g.Name)];
                labels.Add(match, choices);
            }
            var initial = indexes.GetValueOrDefault(source.GroupIds[index] ?? Guid.Empty);
            result[index] = new(index + 1, source.TrackNames[index], choices, initial,
                selected =>
                {
                    source.GroupIds[number] = selected == 0 ? null : groups[selected - 1].Id;
                    changed.Add(source.AssetId);
                });
        }
        return result;
    }

    partial void OnSearchChanged(string? value)
    {
        var term = value?.Trim();
        Visible = string.IsNullOrEmpty(term)
            ? rows
            : rows.Where(row => row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Number.Contains(term, StringComparison.Ordinal)).ToArray();
    }

    [RelayCommand]
    private void Reset()
    {
        if (current is not null)
        {
            changed.Add(current.AssetId);
        }
        foreach (var row in rows)
        {
            row.SelectedIndex = 0;
        }
    }

    [RelayCommand]
    private void Save()
    {
        if (Reading)
        {
            return;
        }
        if (string.IsNullOrWhiteSpace(SchemeName))
        {
            Error = UiLanguage.Get("GroupSchemeRequired");
            return;
        }
        var definitions = new List<NoteGroupDefinition>();
        foreach (var group in Groups)
        {
            try
            {
                definitions.Add(group.Read(true));
            }
            catch (InvalidDataException error)
            {
                SelectedGroup = group;
                Error = error.Message;
                return;
            }
        }
        // Keep ambiguous track assignments. Opening or renaming must preserve the original media's track IDs.
        var retained = original.Assignments.Where(a => review.Contains(a.AssetId) && !changed.Contains(a.AssetId));
        var active = assignments.Values.Where(a => !review.Contains(a.AssetId) || changed.Contains(a.AssetId));
        var valid = definitions.Select(g => g.Id).ToHashSet();
        var mapped = active.Concat(retained).Select(a => a with
        {
            GroupIds = a.GroupIds.Select(id => id is { } key && valid.Contains(key) ? id : null).ToArray()
        }).Where(a => a.GroupIds.Any(id => id.HasValue)).ToArray();
        CloseRequested?.Invoke(original with
        {
            Name = SchemeName.Trim(), Groups = definitions.ToArray(), Assignments = mapped
        });
    }

    [RelayCommand]
    private void Cancel() => CloseRequested?.Invoke(null);
}
