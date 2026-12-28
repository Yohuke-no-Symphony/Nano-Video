using CommunityToolkit.Mvvm.ComponentModel;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Graph;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Workbench;
using VisualMusic.Graph;

namespace VisualMusic.Desktop.Assets;

internal sealed partial class AssetTreeViewModel : ObservableObject
{
    private readonly HashSet<Guid> collapsed = [];
    private readonly HashSet<Guid> searchCollapsed = [];
    private Dictionary<Guid, AssetTreeRow> folders = [];
    private ProjectDocument document = null!;
    private HashSet<Guid> Collapsed => string.IsNullOrWhiteSpace(Search) ? collapsed : searchCollapsed;

    public event Action<ProjectDocument>? EditRequested;
    public event Action<Guid>? ScriptRequested;
    public event Action<Guid>? TimelineRequested;
    public event Action<Guid>? GraphRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Empty))]
    private AssetTreeRow[] visible = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRename))]
    [NotifyPropertyChangedFor(nameof(CanMoveSelection))]
    [NotifyPropertyChangedFor(nameof(CanRemove))]
    [NotifyPropertyChangedFor(nameof(CanRelink))]
    [NotifyPropertyChangedFor(nameof(CanSetMaster))]
    [NotifyPropertyChangedFor(nameof(InScripts))]
    [NotifyPropertyChangedFor(nameof(InGraphs))]
    [NotifyPropertyChangedFor(nameof(InEffects))]
    [NotifyPropertyChangedFor(nameof(CanCreateFolder))]
    [NotifyPropertyChangedFor(nameof(InTimelines))]
    [NotifyPropertyChangedFor(nameof(SelectedScript))]
    [NotifyPropertyChangedFor(nameof(SelectedScriptFolder))]
    private AssetTreeRow? selected;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Searching))]
    private string? search;

    [ObservableProperty]
    private bool canCollect;

    [ObservableProperty]
    private bool hasEditableGraph;

    public bool Searching => !string.IsNullOrWhiteSpace(Search);
    public bool Empty => Visible.Length == 0;
    public bool CanRename => Selected is { Editable: true };
    public bool CanCreateFolder => Selected?.ReadOnly != true && CurrentFolder != AssetFolders.MediaRoot;
    public bool CanMoveSelection => Selected is { Editable: true } row && folders.Keys.Any(id => CanMove(row, id));
    public bool CanRemove => Selected is { Editable: true, References: 0, ActiveTimeline: false };
    public bool InEffects => Selected?.RootId == AssetFolders.EffectRoot;
    public bool InTimelines => Selected?.RootId == AssetFolders.TimelineRoot;
    public bool InGraphs => Selected?.RootId == AssetFolders.GraphRoot;
    public bool SelectedScript => Selected is { Script: true, CanInsert: true };
    public bool SelectedScriptFolder => InScripts && Selected!.IsFolder;
    public bool CanRelink => Selected?.Asset is not null;
    public bool CanSetMaster => Selected is { Asset.Kind: AssetKind.Audio, Master: false, Missing: false };
    public Guid CurrentFolder => Selected is { IsFolder: true } row ? row.Id : Selected?.ParentId ?? AssetFolders.VisualRoot;
    public bool InScripts => Selected?.RootId == AssetFolders.ScriptRoot;
    public Guid ScriptFolder => InScripts ? CurrentFolder : AssetFolders.ScriptRoot;

    public void SelectScript(Guid id)
    {
        var node = AssetFolders.Scripts(document).Single(script => script.Id == id);
        Reveal(AssetFolders.FolderOf(document, node));
        Rebuild();
        Selected = Visible.Single(row => row.Script && row.Id == id);
    }

    public void Reset()
    {
        collapsed.Clear();
        Search = null;
        Selected = null;
    }

    public void SetContext(ProjectDocument current, ProjectFile? file)
    {
        current = ScriptAssets.Normalize(current);
        document = current;
        CanCollect = current.Assets.Any(asset => asset.Linked);
        folders = AssetFolders.All(document).ToDictionary(folder => folder.Id,
            folder => new AssetTreeRow(folder.Id,
                AssetFolders.IsFixed(folder.Id) ? UiLanguage.Translate(folder.Name) : folder.Name, folder.ParentId)
            {
                Folder = folder
            });
        AddPresets();
        foreach (var folder in folders.Values.Where(row => row.ParentId.HasValue))
        {
            folders[folder.ParentId!.Value].Children.Add(folder);
        }
        var allNodes = ProjectReferences.Nodes(current).ToArray();
        var sequences = ProjectReferences.Sequences(current).ToArray();
        var mediaRefs = sequences.SelectMany(ProjectReferences.Media)
            .Concat(allNodes.Select(n => n.AssetId).OfType<Guid>())
            .Concat(current.Timelines.Where(t => t.Id != current.TimelineId).Select(t => t.MasterId).OfType<Guid>())
            .ToLookup(id => id);
        var graphRefs = sequences.SelectMany(ProjectReferences.Effects).Select(effect => effect.GraphId)
            .Concat(allNodes.Select(n => n.GraphId).OfType<Guid>()).ToLookup(id => id);
        foreach (var asset in current.Assets)
        {
            var parent = AssetFolders.FolderOf(current, asset);
            var path = file is null ? asset.Path : AssetCatalog.Resolve(file, asset);
            var missing = !File.Exists(path);
            var master = asset.Id == current.MasterId;
            var kind = asset.Kind switch
            {
                AssetKind.Image => "图片",
                AssetKind.Video => "视频",
                AssetKind.Midi => Path.GetExtension(path).Equals(".json", StringComparison.OrdinalIgnoreCase)
                    ? "JSON 事件谱" : "MIDI",
                _ => master ? "主音轨" : "音频"
            };
            var state = missing ? "文件缺失" : asset.Linked ? "链接" : "工程副本";
            folders[parent].Children.Add(new(asset.Id, asset.Name, parent)
            {
                Asset = asset, Master = master, Missing = missing, References = mediaRefs[asset.Id].Count(),
                Details = $"{UiLanguage.Translate(kind)}  ·  {UiLanguage.Translate(state)}\n{path}"
            });
        }
        foreach (var timeline in current.Timelines)
        {
            var parent = AssetDisk.Folder(current, timeline.Path, AssetFolders.TimelineRoot);
            folders[parent].Children.Add(new(timeline.Id, timeline.Name, parent)
            {
                Timeline = true, ActiveTimeline = timeline.Id == current.TimelineId, Details = timeline.Path
            });
        }
        foreach (var graph in current.Graphs)
        {
            var parent = AssetDisk.Folder(current, graph.Path, AssetFolders.DefaultRoot(graph.Kind));
            folders[parent].Children.Add(new(graph.Id, graph.Name, parent)
            {
                Graph = true, References = graphRefs[graph.Id].Count(), Details = graph.Path,
                IsEffectGraph = graph.Kind != GraphKind.Subgraph
            });
        }
        var instances = allNodes.ToLookup(node => node.ScriptId ?? node.Id);
        foreach (var node in current.Scripts)
        {
            var parent = AssetFolders.FolderOf(current, node);
            folders[parent].Children.Add(new(node.Id, node.Path is null ? node.Label : Path.GetFileName(node.Path), parent)
            {
                ScriptKind = node.Kind, CanInsert = node.IsNode, Missing = node.Missing, References = instances[node.Id].Count(),
                Details = $"{UiLanguage.Translate(NodeCatalog.Kinds[node.Kind])}  ·  {UiLanguage.Format("AssetScriptCount", instances[node.Id].Count())}"
            });
        }
        foreach (var root in folders.Values.Where(row => row.ParentId is null))
        {
            Prepare(root, root.Id, 0);
        }
        Rebuild();
    }

    private void AddPresets()
    {
        var root = new Guid("00000000-0000-0000-0000-000000000010");
        var name = UiLanguage.Get("BuiltinPresets");
        folders.Add(root, new(root, name, null) { Folder = new(root, null, name), ReadOnly = true });
        var index = 0;
        foreach (var category in TransitionPresets.All.GroupBy(g => g.Category))
        {
            var id = new Guid(++index, 0, 0, new byte[8]);
            var title = UiLanguage.Translate(category.Key);
            var parent = new AssetTreeRow(id, title, root) { Folder = new(id, root, title), ReadOnly = true };
            folders.Add(id, parent);
            foreach (var preset in category)
            {
                parent.Children.Add(new(preset.Id, UiLanguage.Translate(preset.Name), id)
                {
                    Graph = true, IsEffectGraph = true, ReadOnly = true, PresetId = preset.Id, Details = title
                });
            }
        }
    }

    private static void Prepare(AssetTreeRow row, Guid root, int depth)
    {
        row.RootId = root;
        row.Indent = depth * 13;
        if (!row.IsFolder)
        {
            return;
        }
        if (row.Id != AssetFolders.MediaRoot && !row.ReadOnly)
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
        Rebuild();
    }

    private void Rebuild()
    {
        var previous = Selected;
        var rows = new List<AssetTreeRow>();
        var query = Search?.Trim() ?? "";
        foreach (var root in folders.Values.Where(row => row.ParentId is null))
        {
            Append(root, query.Length == 0);
        }
        Visible = rows.ToArray();
        Selected = rows.FirstOrDefault(row => row.Id == previous?.Id && row.IsFolder == previous.IsFolder &&
            row.Script == previous.Script);

        void Append(AssetTreeRow row, bool include)
        {
            var matches = include || row.Name.Contains(query, StringComparison.OrdinalIgnoreCase);
            if (!row.IsFolder)
            {
                if (matches)
                {
                    rows.Add(row);
                }
                return;
            }

            var start = rows.Count;
            rows.Add(row);
            row.Expanded = !Collapsed.Contains(row.Id);
            foreach (var child in row.Children)
            {
                Append(child, matches);
            }
            if (!matches && rows.Count == start + 1)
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
        if (row.IsFolder)
        {
            if (!Collapsed.Add(row.Id))
            {
                Collapsed.Remove(row.Id);
            }
            Rebuild();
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
    }

    public void SelectParent()
    {
        if (Selected?.ParentId is { } id)
        {
            Selected = folders[id];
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
        var updated = row.Graph || row.Timeline ? ChangeFile(row, row.ParentId!.Value, name)
            : row.IsFolder ? AssetFolders.Rename(document, row.Id, name)
            : row.Script ? AssetFolders.RenameScript(document, row.Id, name)
            : AssetFolders.RenameAsset(document, row.Id, name);
        EditRequested?.Invoke(updated);
    }

    public bool CanMove(AssetTreeRow row, Guid destination)
    {
        if (!row.Editable || row.ParentId == destination || !folders.ContainsKey(destination))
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

    public IEnumerable<(Guid Id, string Path)> Destinations(AssetTreeRow row)
    {
        foreach (var folder in folders.Values.Where(item => CanMove(row, item.Id)))
        {
            var path = folder.Name;
            var current = folder;
            while (current.ParentId is { } parent)
            {
                current = folders[parent];
                path = $"{current.Name} / {path}";
            }
            yield return (folder.Id, path);
        }
    }

    public void Move(AssetTreeRow row, Guid destination)
    {
        if (!CanMove(row, destination))
        {
            return;
        }
        var updated = row.Graph || row.Timeline ? ChangeFile(row, destination, row.Name)
            : row.IsFolder ? AssetFolders.Move(document, row.Id, destination)
            : row.Script ? AssetFolders.MoveScript(document, row.Id, destination)
            : AssetFolders.MoveAsset(document, row.Id, destination);
        Reveal(destination);
        Selected = row;
        EditRequested?.Invoke(updated);
    }

    private ProjectDocument ChangeFile(AssetTreeRow row, Guid destination, string name)
    {
        var folder = AssetFolders.RelativePath(document, destination);
        var path = TimelineFiles.RelativeName(folder, name, row.Graph ? ".vmgraph" : ".vmtimeline");
        if (folders[destination].Children.Any(r => r.Id != row.Id && r.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidDataException("当前目录已有同名文件。");
        }
        return row.Graph ? document with
        {
            Graphs = document.Graphs.Select(g => g.Id == row.Id ? g with { Path = path, Name = name } : g).ToArray()
        } : document with
        {
            TimelineName = document.TimelineId == row.Id ? name : document.TimelineName,
            Timelines = document.Timelines.Select(t => t.Id == row.Id ? t with { Path = path, Name = name } : t).ToArray()
        };
    }

    private void Reveal(Guid folder)
    {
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
        if (!row.Editable || row.References != 0 || row.ActiveTimeline)
        {
            return;
        }
        if (row.IsFolder)
        {
            EditRequested?.Invoke(AssetFolders.Delete(document, row.Id));
        }
        else if (row.Timeline)
        {
            EditRequested?.Invoke(document with { Timelines = document.Timelines.Where(t => t.Id != row.Id).ToArray() });
        }
        else if (row.Graph)
        {
            EditRequested?.Invoke(document with { Graphs = document.Graphs.Where(g => g.Id != row.Id).ToArray() });
        }
        else if (row.Asset is { } asset)
        {
            EditRequested?.Invoke(AssetFolders.Prune(document with
            {
                Assets = document.Assets.Where(item => item.Id != asset.Id).ToArray(),
                MasterId = document.MasterId == asset.Id ? null : document.MasterId
            }));
        }
    }

    public void SetMaster()
    {
        if (CanSetMaster)
        {
            EditRequested?.Invoke(document with { MasterId = Selected!.Id });
        }
    }
}
