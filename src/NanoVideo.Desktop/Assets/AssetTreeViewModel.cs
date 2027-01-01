using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;
using NanoVideo.Graph;

namespace NanoVideo.Desktop.Assets;

internal sealed partial class AssetTreeViewModel : ObservableObject
{
    public const double LIST_SIZE = 16;
    public const double MAX_THUMBNAIL_SIZE = 128;
    internal ReferencePreviewCache Previews { get; } = new();
    internal HardwareMode PreviewDecodeMode { get; set; }
    private readonly HashSet<Guid> collapsed = [];
    private readonly HashSet<Guid> searchCollapsed = [];
    private readonly HashSet<Guid> allPluginTypes = [];
    private readonly Dictionary<Guid, (string Path, string? Revision, PluginTypeInfo[] Types)> pluginTypes = [];
    private Dictionary<Guid, AssetTreeRow> folders = [];
    private ProjectDocument document = null!;
    private HashSet<Guid> Collapsed => string.IsNullOrWhiteSpace(Search) ? collapsed : searchCollapsed;

    public Func<string, string?>? TypeIcon { get; set; }
    public event Action<ProjectDocument>? EditRequested;
    public event Action<Guid>? ScriptRequested;
    public event Action<Guid>? TimelineRequested;
    public event Action<Guid>? GraphRequested;
    public event Action<AssetTreeRow>? PluginTypeRequested;

    public event Action<AssetTreeRow>? FileRequested;
    public IEnumerable<NamedSubclip> Subclips(Guid asset) =>
        document.Subclips.Where(item => item.Selection.AssetId == asset);
    public event Action? Rebuilding;
    public event Action? Rebuilt;
    public event Action? FileNamesChanged;
    public bool ShowFileExtensions
    {
        get;
        set
        {
            if (!SetProperty(ref field, value))
            {
                return;
            }
            foreach (var row in index.Values)
            {
                row.ShowFileExtensions = value;
            }
            OnPropertyChanged(nameof(SelectionTitle));
            FileNamesChanged?.Invoke();
        }
    } = true;

    public bool OpenScriptsExternally { get; set; } = true;
    private Dictionary<Guid, AssetTreeRow> index = [];
    private Dictionary<Guid, AssetInfo> descriptions = [];
    internal AssetTreeIndex? OpeningIndex { private get; set; }
    private Guid location = AssetFolders.Root;
    private bool revealing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Empty))]
    private AssetTreeRow[] visible = [];

    [ObservableProperty]
    private AssetTreeRow[] directories = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Thumbnails))]
    private bool twoColumns;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Thumbnails))]
    [NotifyPropertyChangedFor(nameof(SmallTiles))]
    private double thumbnailSize = 64;

    [ObservableProperty]
    private string breadcrumb = "Assets";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanCreateFolder))]
    [NotifyPropertyChangedFor(nameof(SelectedScript))]
    [NotifyPropertyChangedFor(nameof(DetailRow))]
    [NotifyPropertyChangedFor(nameof(SelectionTitle))]
    [NotifyPropertyChangedFor(nameof(CanBrowseReferences))]
    private AssetTreeRow? selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailRow))]
    [NotifyPropertyChangedFor(nameof(SelectionTitle))]
    [NotifyPropertyChangedFor(nameof(CanBrowseReferences))]
    [NotifyPropertyChangedFor(nameof(SelectedScript))]
    private int selectionCount;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Searching))]
    private string? search;

    [ObservableProperty]
    private bool hasEditableGraph;

    public bool Thumbnails => TwoColumns && ThumbnailSize > LIST_SIZE;
    public bool SmallTiles => ThumbnailSize < 48;
    public bool Searching => !string.IsNullOrWhiteSpace(Search);
    public bool Empty => Visible.Length == 0;
    public bool CanRename => Selected is { Editable: true };
    public bool CanCreateFolder => Selected?.ReadOnly != true && (Selected is not null || CurrentDirectory?.ReadOnly != true);
    public bool CanMoveSelection => Selected is { Editable: true } row && folders.Keys.Any(id => CanMove(row, id));
    public bool CanRemove => Selected is { Editable: true } row && RemovalBlock([row]) is null;
    public bool SelectedScript => SelectionCount <= 1 && Selected is { Script: true, CanInsert: true };
    public bool CanRelink => Selected is { Asset: not null, ReadOnly: false };
    public AssetTreeRow? CurrentDirectory => folders.GetValueOrDefault(location);
    public AssetTreeRow? DetailRow => SelectionCount > 1 ? null : Selected ?? CurrentDirectory;
    public string? SelectionTitle => SelectionCount > 1
        ? UiLanguage.Format("ProjectSelectionCount", SelectionCount) : DetailRow is { } row ? PathOf(row) : null;
    public bool CanBrowseReferences => DetailRow is { ReferencedBy.Count: > 0 } or { Dependencies.Count: > 0 };
    public Guid CurrentFolder => Selected is { ReadOnly: false } row ? FolderFor(row) :
        CurrentDirectory is { ReadOnly: false } folder ? folder.Id : AssetFolders.Root;
    internal Guid FolderFor(AssetTreeRow row) => row.IsFolder ? row.Id :
        (row.ParentAssetId is { } parent ? Find(parent)?.ParentId : row.ParentId) ?? AssetFolders.Root;
    public Guid ScriptFolder => CurrentFolder;
    public AssetTreeRow? Find(Guid id) => index.GetValueOrDefault(id);
    internal IReadOnlyCollection<AssetInfo> IndexedAssets => descriptions.Values;
    public AssetInfo? Describe(Guid id) => descriptions.GetValueOrDefault(id) ?? DefaultFonts.Describe(id);

    public void SelectResource(Guid id)
    {
        if (Find(id) is not { } row)
        {
            return;
        }
        RevealResource(row);
        Selected = row;
    }

    public void RevealResource(AssetTreeRow row, AssetTreeRow[]? retain = null)
    {
        // Clearing search must not rebuild an intermediate directory and discard a multi-selection.
        revealing = true;
        try
        {
            Reveal(row.ParentId ?? row.Id);
        }
        finally
        {
            revealing = false;
        }
        Rebuild(retain);
    }

    public void Reset()
    {
        collapsed.Clear();
        allPluginTypes.Clear();
        pluginTypes.Clear();
        location = AssetFolders.Root;
        Search = null;
        Selected = null;
    }

    public void SetContext(ProjectDocument current, ProjectFile? file)
    {
        current = ScriptAssets.Normalize(current);
        if (!ReferenceEquals(OpeningIndex?.Document, current))
        {
            OpeningIndex = null;
        }
        document = current;
        descriptions = (OpeningIndex?.Items ?? AssetDatabase.DescribeAssets(current)).ToDictionary(item => item.Id);
        var projectFolders = AssetFolders.All(document);
        // AssetDisk.Folder matches exact paths, whereas AssetInfo.FolderId also accepts case and normalization variants.
        var folderIds = projectFolders.ToDictionary(folder => descriptions[folder.Id].Path!, folder => folder.Id,
            StringComparer.Ordinal);
        Guid FolderForPath(string path) =>
            folderIds.GetValueOrDefault(Path.GetDirectoryName(path)?.Replace('\\', '/') ?? "", AssetFolders.Root);

        folders = projectFolders.ToDictionary(folder => folder.Id,
            folder => new AssetTreeRow(folder.Id, folder.Name, folder.ParentId)
            {
                Folder = folder, FilePath = file is null ? null : Path.Combine(file.DirectoryPath, descriptions[folder.Id].Path!)
            });
        string? Full(string? path) => file is null || string.IsNullOrEmpty(path) ? path : Path.Combine(file.DirectoryPath, path);
        AddPresets();
        foreach (var folder in folders.Values.Where(row => row.ParentId.HasValue))
        {
            folders[folder.ParentId!.Value].Children.Add(folder);
        }
        var members = new List<AssetTreeRow>();
        void Add(AssetTreeRow row)
        {
            if (row.ParentAssetId.HasValue)
            {
                members.Add(row);
            }
            else
            {
                folders[row.ParentId!.Value].Children.Add(row);
            }
        }
        foreach (var asset in current.Assets)
        {
            var parent = AssetFolders.FolderOf(current, asset);
            var path = file is null ? asset.Path : AssetCatalog.Resolve(file, asset);
            var missing = !File.Exists(path);
            var kind = asset.Kind switch
            {
                AssetKind.Image => UiLanguage.Get("AssetImages"),
                AssetKind.Video => UiLanguage.Get("AssetVideos"),
                AssetKind.Midi => Path.GetExtension(path).Equals(".nvasset", StringComparison.OrdinalIgnoreCase)
                    ? UiLanguage.Get("AssetEvents") : "MIDI",
                _ => UiLanguage.Get("AssetAudio")
            };
            Add(new(asset.Id, asset.Name, asset.Origin?.ParentId ?? parent)
            {
                Asset = asset, Missing = missing, FilePath = path, ReadOnly = asset.Origin is not null,
                CustomIcon = asset.Icon is null ? null : AssetIcons.ResolveIcon(file, asset.Icon, Previews, AssetIcons.Media(asset)),
                Preview = !missing && asset.Kind is AssetKind.Audio or AssetKind.Image or AssetKind.Video
                    ? (size, token) => Previews.ReadMediaAsync(path, asset, PreviewDecodeMode, size, token, file?.CacheProjectDirectory) : null,
                Details = $"{kind}\n{path}"
            });
        }
        foreach (var timeline in current.Timelines)
        {
            var parent = FolderForPath(timeline.Path);
            folders[parent].Children.Add(new(timeline.Id, timeline.Name, parent)
            {
                Timeline = true, Variant = timeline.Variant, ActiveTimeline = timeline.Id == current.TimelineId,
                FilePath = Full(timeline.Path), Details = timeline.Path
            });
        }
        foreach (var graph in current.Graphs)
        {
            var parent = FolderForPath(graph.Path);
            folders[parent].Children.Add(new(graph.Id, graph.Name, parent)
            {
                Graph = true, IsEffectGraph = graph.HasTimelineOutput, FilePath = Full(graph.Path), Details = graph.Path,
                Kind = graph.Kind
            });
        }
        foreach (var node in current.Scripts)
        {
            var parent = AssetFolders.FolderOf(current, node);
            folders[parent].Children.Add(new(node.Id, node.Path is null ? node.Label : Path.GetFileName(node.Path), parent)
            {
                ScriptKind = node.Kind, CanInsert = node.IsNode, Missing = node.Missing, FilePath = Full(node.Path),
                Details = $"{UiLanguage.Get(node.Kind + "Item")}\n{node.Path}"
            });
        }
        var binaries = current.Resources.Where(PluginLibraries.IsManaged).Where(item => !item.Missing)
            .Select(item => item.Id).ToHashSet();
        foreach (var id in pluginTypes.Keys.Where(id => !binaries.Contains(id)).ToArray())
        {
            pluginTypes.Remove(id);
            allPluginTypes.Remove(id);
        }
        foreach (var resource in current.Resources)
        {
            var parent = resource.Origin?.ParentId ?? FolderForPath(resource.Path);
            var data = resource.Extension == ".nvasset" ? DataAssetDocument.Parse(resource.Source) : null;
            Add(new(resource.Id, resource.Name, parent)
            {
                IsRigMask = data?.TypeId == RigMask.TYPE_ID,
                CustomIcon = PluginLibraries.IsPlugin(resource) ? "PackageVariantClosed" :
                    data is null ? null : AssetIcons.ResolveIcon(file, data.Icon ?? TypeIcon?.Invoke(data.TypeId), Previews,
                    data.TypeId == RigMask.TYPE_ID ? "RigMask" : "DataAsset"),
                ReadOnly = resource.Origin is not null, Resource = resource, Missing = resource.Missing, Details = resource.Path,
                FilePath = file is not null && resource.Origin is not null
                    ? AssetDisk.Resolve(file.DirectoryPath, resource.Path) : Full(resource.Path)
            });
            if (file is not null && binaries.Contains(resource.Id))
            {
                var path = AssetDisk.Resolve(file.DirectoryPath, resource.Path);
                var revision = resource.Plugin?.ContentHash ?? resource.Revision;
                if (!pluginTypes.TryGetValue(resource.Id, out var cached) || cached.Path != path || cached.Revision != revision)
                {
                    pluginTypes[resource.Id] = (path, revision, PluginTypeInfo.Read(path));
                }
                foreach (var child in PluginRows(resource.Id))
                {
                    Add(child);
                }
            }
        }
        var parents = folders.Values.SelectMany(row => row.Children).Where(row => !row.IsFolder).ToDictionary(row => row.Id);
        foreach (var output in members)
        {
            if (parents.TryGetValue(output.ParentId!.Value, out var parent))
            {
                if (!index.TryGetValue(parent.Id, out var before) || !before.HasOutputs)
                {
                    collapsed.Add(parent.Id);
                }
                parent.Children.Add(output);
            }
        }
        var roots = folders.Values.Where(row => row.ParentId is null).ToArray();
        foreach (var root in roots)
        {
            Prepare(root, root.Id, 0);
        }
        index = roots.SelectMany(row => row.DescendantsAndSelf(includeTypes: true)).ToDictionary(row => row.Id);
        foreach (var item in index.Values.Where(row => !row.IsFolder && (row.Origin is not null || !row.ReadOnly && row.Asset is null)))
        {
            // Count individual uses while showing each referring file once.
            var references = OpeningIndex?.References.GetValueOrDefault(item.Id) ?? AssetTreeIndex.Resolve(current, item.Id);
            foreach (var id in references)
            {
                if (index.TryGetValue(id, out var dependency))
                {
                    dependency.References++;
                    item.MissingReference |= dependency.Missing;
                    if (!item.Dependencies.Contains(dependency))
                    {
                        item.Dependencies.Add(dependency);
                        dependency.ReferencedBy.Add(item);
                    }
                }
                else if (id != Guid.Empty)
                {
                    item.MissingReference = true;
                }
            }
        }
        foreach (var node in current.Graph?.Nodes ?? [])
        {
            foreach (var id in new[] { node.ScriptId ?? node.Id, node.GraphId, node.AssetId }.OfType<Guid>())
            {
                if (Find(id) is { } dependency)
                {
                    dependency.References++;
                }
            }
        }
        foreach (var row in index.Values)
        {
            descriptions[row.Id] = descriptions.TryGetValue(row.Id, out var info)
                ? info with { Name = row.Name, Missing = row.Missing, MissingReference = row.MissingReference }
                : new(row.Id, row.Name, row.IsFolder ? AssetType.Folder : row.PluginType is not null ? AssetType.Resource : AssetType.Graph,
                    null, row.ParentId ?? row.Id, "", GraphKind: row.Kind);
        }
        Rebuild();
    }

    public bool ShowsAllTypes(Guid id) => allPluginTypes.Contains(id);

    private IEnumerable<AssetTreeRow> PluginRows(Guid id)
    {
        foreach (var type in pluginTypes[id].Types.Where(type => type.Role is not null || ShowsAllTypes(id)))
        {
            var key = new AssetOrigin(id, "type:" + type.FullName, type.Name).StableId();
            yield return new(key, type.Name, id)
            {
                PluginType = type, ReadOnly = true, CustomIcon = "Code", Details = type.FullName
            };
        }
    }

    public void ShowPluginTypes(Guid id, bool showAll)
    {
        if (Find(id) is not { } row || !pluginTypes.ContainsKey(id) || ShowsAllTypes(id) == showAll)
        {
            return;
        }
        if (showAll)
        {
            allPluginTypes.Add(id);
        }
        else
        {
            allPluginTypes.Remove(id);
        }
        foreach (var child in row.Children.Where(child => child.PluginType is not null))
        {
            index.Remove(child.Id);
            descriptions.Remove(child.Id);
        }
        row.Children.RemoveAll(child => child.PluginType is not null);
        foreach (var child in PluginRows(id))
        {
            index.Add(child.Id, child);
            descriptions[child.Id] = new(child.Id, child.Name, AssetType.Resource, null, id, "");
            row.Children.Add(child);
        }
        row.Count = 0;
        Prepare(row, row.RootId, (int)(row.Indent / 13));
        Collapsed.Remove(id);
        row.NotifyOutputsChanged();
        Rebuild();
    }

    private void AddPresets()
    {
        var root = new Guid("00000000-0000-0000-0000-000000000010");
        var name = UiLanguage.Get("BuiltinPresets");
        folders.Add(root, new(root, name, null) { Folder = new(root, null, name), ReadOnly = true });
        var index = 0;
        var projectGraphs = document.Graphs.Select(graph => graph.Id).ToHashSet();
        var presets = GraphPresets.All.Where(preset => !projectGraphs.Contains(preset.Id));
        foreach (var category in presets.GroupBy(preset => GraphPresets.CategoryId(preset)!))
        {
            var id = new Guid(++index, 0, 0, new byte[8]);
            var title = UiLanguage.Get(category.Key);
            var parent = new AssetTreeRow(id, title, root) { Folder = new(id, root, title), ReadOnly = true };
            folders.Add(id, parent);
            foreach (var preset in category)
            {
                parent.Children.Add(new(preset.Id, UiLanguage.Get(GraphPresets.NameId(preset)!), id)
                {
                    Graph = true, IsEffectGraph = preset.HasTimelineOutput, Kind = preset.Kind, ReadOnly = true, PresetId = preset.Id, Details = title
                });
            }
        }
    }

    private void Prepare(AssetTreeRow row, Guid root, int depth)
    {
        row.ShowFileExtensions = ShowFileExtensions;
        row.RootId = root;
        row.Indent = depth * 13;
        if (!row.IsFolder && !row.HasOutputs)
        {
            return;
        }
        if (!row.ReadOnly)
        {
            row.Children.Sort((first, second) => first.IsFolder != second.IsFolder
                ? second.IsFolder.CompareTo(first.IsFolder)
                : StringComparer.CurrentCultureIgnoreCase.Compare(first.Name, second.Name));
        }
        foreach (var child in row.Children)
        {
            Prepare(child, child.IsFixed ? child.Id : root, depth + 1);
            row.Count += child.IsFolder ? child.Count : 1;
        }
    }

    partial void OnSearchChanged(string? value)
    {
        searchCollapsed.Clear();
        if (!revealing)
        {
            Rebuild();
        }
    }

    partial void OnTwoColumnsChanged(bool value)
    {
        if (Selected is { } row)
        {
            location = FolderFor(row);
        }
        Rebuild();
    }

    public void Navigate(Guid id)
    {
        if (folders.ContainsKey(id))
        {
            Selected = null;
            Reveal(id);
            Rebuild();
        }
    }

    public void Toggle(AssetTreeRow row)
    {
        if (!Collapsed.Add(row.Id))
        {
            Collapsed.Remove(row.Id);
        }
        Rebuild();
    }

    private void Rebuild(AssetTreeRow[]? retain = null)
    {
        if (CurrentDirectory is null)
        {
            location = AssetFolders.Root;
        }
        var previous = Selected?.Id;
        Rebuilding?.Invoke();
        var rows = new List<AssetTreeRow>();
        var directories = new List<AssetTreeRow>();
        var query = new AssetQuery(Search ?? "");
        foreach (var root in folders.Values.Where(row => row.ParentId is null))
        {
            Append(root, !Searching, true);
        }
        if (TwoColumns && !Searching && CurrentDirectory is { } folder)
        {
            foreach (var entry in folder.Children)
            {
                rows.Add(entry);
                if (entry.HasOutputs && entry.Expanded)
                {
                    rows.AddRange(entry.Children);
                }
            }
        }
        // A selection made through an editor command can span folders in the split layout.
        if (retain is not null)
        {
            var included = rows.Select(row => row.Id).ToHashSet();
            rows.AddRange(retain.Where(row => included.Add(row.Id)));
        }
        Directories = directories.ToArray();
        Breadcrumb = CurrentDirectory is { } current ? PathOf(current) : "Assets";
        foreach (var row in rows)
        {
            row.Columns = TwoColumns;
        }
        Visible = rows.ToArray();
        Selected = rows.FirstOrDefault(row => row.Id == previous);
        OnPropertyChanged(nameof(CurrentDirectory));
        OnPropertyChanged(nameof(CanCreateFolder));
        OnPropertyChanged(nameof(DetailRow));
        OnPropertyChanged(nameof(SelectionTitle));
        OnPropertyChanged(nameof(CanBrowseReferences));
        Rebuilt?.Invoke();

        void Append(AssetTreeRow row, bool include, bool showDirectory)
        {
            var item = descriptions[row.Id];
            var matches = include || query.MatchesName(item);
            var accepted = !Searching || query.Matches(item, matches, target => row.Dependencies.Any(child => child.Id == target));
            if (!row.IsFolder && !row.HasOutputs)
            {
                if (accepted && (!TwoColumns || Searching))
                {
                    rows.Add(row);
                }
                return;
            }
            row.Expanded = !Collapsed.Contains(row.Id);
            if (showDirectory && row.IsFolder)
            {
                directories.Add(row);
            }
            var start = rows.Count;
            if (!TwoColumns || Searching && accepted)
            {
                rows.Add(row);
            }
            foreach (var child in row.Children)
            {
                Append(child, matches, showDirectory && row.Expanded);
            }
            if (TwoColumns)
            {
                if (Searching && row.HasOutputs && accepted && !row.Expanded)
                {
                    rows.RemoveRange(start + 1, rows.Count - start - 1);
                }
                return;
            }
            if (!accepted && rows.Count == start + 1)
            {
                rows.RemoveAt(start);
            }
            else if (!row.Expanded)
            {
                rows.RemoveRange(start + 1, rows.Count - start - 1);
            }
        }
    }

    public void Activate(AssetTreeRow row)
    {
        Selected = row;
        if (row.Missing)
        {
            return;
        }
        if (row.IsFolder)
        {
            if (TwoColumns)
            {
                Navigate(row.Id);
            }
            else
            {
                Toggle(row);
            }
        }
        else if (row.PluginType is { } type)
        {
            if (type.IsSettings || type.Role == "IDesktopExtension")
            {
                PluginTypeRequested?.Invoke(row);
            }
        }
        else if (row.Resource is { } resource && PluginLibraries.IsPlugin(resource))
        {
            if (row.HasOutputs)
            {
                Toggle(row);
            }
        }
        else if (row.Script)
        {
            ScriptRequested?.Invoke(row.Id);
        }
        else if (row.Timeline)
        {
            TimelineRequested?.Invoke(row.Id);
        }
        else if (row.Graph)
        {
            GraphRequested?.Invoke(row.Id);
        }
        else
        {
            FileRequested?.Invoke(row);
        }
    }

    public void SelectParent()
    {
        if (Selected?.ParentAssetId is { } owner)
        {
            if (Find(owner) is { } row && Visible.Contains(row))
            {
                Selected = row;
            }
            else
            {
                SelectResource(owner);
            }
        }
        else if (TwoColumns && CurrentDirectory?.ParentId is { } parent)
        {
            Navigate(parent);
        }
        else if (Selected?.ParentId is { } id)
        {
            Selected = Find(id);
        }
    }

    public void CreateFolder(Guid parentId, string name)
    {
        var updated = AssetFolders.Create(document, parentId, name);
        var created = AssetFolders.All(updated).Single(folder => !folders.ContainsKey(folder.Id));
        Reveal(parentId);
        EditRequested?.Invoke(updated);
        Selected = folders.GetValueOrDefault(created.Id);
    }

    public void Rename(AssetTreeRow row, string name)
    {
        if (!row.Editable)
        {
            return;
        }
        if (row.Script && Path.GetExtension(name).Equals(Path.GetExtension(row.Name), StringComparison.OrdinalIgnoreCase))
        {
            name = Path.GetFileNameWithoutExtension(name);
        }
        var updated = row.Graph || row.Timeline || row.Resource is not null
            ? ChangeFile(document, row, row.ParentId!.Value, name)
            : row.IsFolder ? AssetFolders.Rename(document, row.Id, name)
            : row.Script ? AssetFolders.RenameScript(document, row.Id, name)
            : AssetFolders.RenameAsset(document, row.Id, name);
        EditRequested?.Invoke(updated);
    }

    public bool CanMove(AssetTreeRow row, Guid destination)
    {
        if (!row.Movable || row.ParentId == destination || !folders.ContainsKey(destination))
        {
            return false;
        }
        var target = folders[destination];
        if (row.RootId != target.RootId)
        {
            return false;
        }
        while (true)
        {
            if (row.IsFolder && row.Id == target.Id)
            {
                return false;
            }
            if (target.ParentId is not { } parent)
            {
                return true;
            }
            target = folders[parent];
        }
    }

    public string PathOf(AssetTreeRow row)
    {
        var path = row.Name;
        while (row.ParentId is { } parent)
        {
            row = index[parent];
            path = $"{row.Name} / {path}";
        }
        return path;
    }

    public IEnumerable<(Guid Id, string Path)> Destinations(AssetTreeRow[] rows) =>
        folders.Values.Where(item => rows.All(row => CanMove(row, item.Id)))
            .Select(folder => (folder.Id, PathOf(folder)));

    public AssetTreeRow[] TopLevel(IEnumerable<AssetTreeRow> rows)
    {
        var selection = rows.DistinctBy(row => row.Id).ToDictionary(row => row.Id);
        return selection.Values.Where(row => !HasSelectedAncestor(row)).ToArray();

        bool HasSelectedAncestor(AssetTreeRow row)
        {
            while (row.ParentId is { } id)
            {
                if (selection.ContainsKey(id))
                {
                    return true;
                }
                row = index[id];
            }
            return false;
        }
    }

    public void Move(AssetTreeRow row, Guid destination) => Move([row], destination);

    public void Move(AssetTreeRow[] rows, Guid destination)
    {
        if (rows.Length == 0 || rows.Any(row => !CanMove(row, destination)))
        {
            return;
        }
        var updated = document;
        foreach (var row in rows)
        {
            updated = row.Graph || row.Timeline || row.Resource is not null ? ChangeFile(updated, row, destination, row.Name)
                : row.IsFolder ? AssetFolders.Move(updated, row.Id, destination)
                : row.Script ? AssetFolders.MoveScript(updated, row.Id, destination)
                : AssetFolders.MoveAsset(updated, row.Id, destination);
        }
        Reveal(destination);
        Selected = rows[0];
        EditRequested?.Invoke(updated);
    }

    private ProjectDocument ChangeFile(ProjectDocument current, AssetTreeRow row, Guid destination, string name)
    {
        var folder = AssetFolders.RelativePath(current, destination);
        if (row.Resource is { } resource)
        {
            if (current.Resources.FirstOrDefault(item => item.Id == row.Id) != resource)
            {
                throw new IOException(UiLanguage.Format("ProjectFileExternalChanges", resource.Path));
            }
            if (name.Length == 0 || name is "." or ".." || name.IndexOfAny(['/', '\\']) >= 0 ||
                name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                throw new InvalidDataException(UiLanguage.Get("AssetNewName"));
            }
            if (!Path.GetExtension(name).Equals(row.Extension, StringComparison.OrdinalIgnoreCase))
            {
                name += row.Extension;
            }
            var target = $"{folder}/{name}";
            if (current.Resources.Any(item => item.Id != row.Id && item.Path.Equals(target, StringComparison.OrdinalIgnoreCase)))
            {
                throw new InvalidDataException(UiLanguage.Get("AssetFileExists"));
            }
            return current with
            {
                Resources = current.Resources.Select(item => item.Id == row.Id ? item with { Path = target } : item).ToArray()
            };
        }
        var path = TimelineFiles.RelativeName(folder, name, row.Graph ? ".nvgraph" : ".nvtimeline");
        if (current.Timelines.Any(item => item.Id != row.Id && item.Path.Equals(path, StringComparison.OrdinalIgnoreCase)) ||
            current.Graphs.Any(item => item.Id != row.Id && item.Path.Equals(path, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException(UiLanguage.Get("AssetFileExists"));
        }
        return row.Graph ? current with
        {
            Graphs = current.Graphs.Select(g => g.Id == row.Id ? g with { Path = path, Name = name } : g).ToArray()
        } : current with
        {
            TimelineName = current.TimelineId == row.Id ? name : current.TimelineName,
            Timelines = current.Timelines.Select(t => t.Id == row.Id ? t with { Path = path, Name = name } : t).ToArray()
        };
    }

    private void Reveal(Guid folder)
    {
        if (Find(folder) is { IsFolder: false, ParentId: { } owner })
        {
            collapsed.Remove(folder);
            folder = owner;
        }
        location = folder;
        Search = null;
        var current = folders[folder];
        while (true)
        {
            collapsed.Remove(current.Id);
            if (current.ParentId is not { } parent)
            {
                return;
            }
            current = folders[parent];
        }
    }

    public void Remove(AssetTreeRow row)
    {
        if (row is { IsFolder: true, Editable: true })
        {
            EditRequested?.Invoke(AssetFolders.Delete(document, row.Id));
        }
        else if (row.Editable && RemovalBlock([row]) is null)
        {
            EditRequested?.Invoke(RemoveSelection([row]));
        }
    }

    public static string? RemovalBlock(AssetTreeRow[] rows)
    {
        var included = rows.SelectMany(row => row.DescendantsAndSelf()).ToHashSet();
        if (included.Any(item => item.ActiveTimeline))
        {
            return UiLanguage.Get("ProjectCurrentInUse");
        }
        // Deleting a material together with its shader is safe if no other resource uses either.
        if (included.Any(item => item.References > 0 &&
            (item.ReferencedBy.Count == 0 || item.ReferencedBy.Any(owner => !included.Contains(owner)))))
        {
            return UiLanguage.Get("AssetInUse");
        }
        return null;
    }

    public ProjectDocument RemoveSelection(AssetTreeRow[] rows)
    {
        if (rows.Any(row => !row.Editable || Find(row.Id) is null))
        {
            throw new InvalidDataException(UiLanguage.Get("AssetInUse"));
        }
        var ids = rows.SelectMany(row => row.DescendantsAndSelf()).Select(row => row.Id).ToHashSet();
        var next = document with
        {
            Folders = document.Folders.Where(item => !ids.Contains(item.Id)).ToArray(),
            Scripts = document.Scripts.Any(item => ids.Contains(item.Id))
                ? document.Scripts.Where(item => !ids.Contains(item.Id)).ToArray() : document.Scripts,
            Assets = document.Assets.Where(item => !ids.Contains(item.Id)).ToArray(),
            Graphs = document.Graphs.Where(item => !ids.Contains(item.Id)).ToArray(),
            Timelines = document.Timelines.Where(item => !ids.Contains(item.Id)).ToArray(),
            Resources = document.Resources.Where(item => !ids.Contains(item.Id)).ToArray()
        };
        AssetRelations.CheckRemoval(document, next);
        return AssetFolders.Prune(next);
    }
}
