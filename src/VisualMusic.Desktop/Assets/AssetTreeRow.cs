using CommunityToolkit.Mvvm.ComponentModel;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Desktop.Workbench;

namespace VisualMusic.Desktop.Assets;

internal sealed partial class AssetTreeRow(Guid id, string name, Guid? parentId) : ObservableObject
{
    public Guid Id { get; } = id;
    public string Name { get; } = name;
    public Guid? ParentId { get; } = parentId;
    public AssetFolder? Folder { get; init; }
    public ProjectAsset? Asset { get; init; }
    public string? ScriptKind { get; init; }
    public bool Timeline { get; init; }
    public bool Graph { get; init; }
    public bool IsEffectGraph { get; init; }
    public bool ActiveTimeline { get; init; }
    public Guid? PresetId { get; init; }
    public bool ReadOnly { get; init; }
    public bool PresetSection => ReadOnly && ParentId is null;
    public bool IsFixed => IsFolder && AssetFolders.IsFixed(Id);
    public bool Editable => !IsFixed && !ReadOnly;
    public bool CanInsert { get; init; }
    public int References { get; init; }
    public bool Master { get; init; }
    public bool Missing { get; init; }
    public string Details { get; init; } = "";
    public List<AssetTreeRow> Children { get; } = [];
    public int Count { get; set; }
    public Guid RootId { get; set; }
    public double Indent { get; set; }
    public bool IsFolder => Folder is not null;
    public bool IsRoot => IsFixed && ParentId is null;
    public bool Linked => Asset?.Linked == true;
    public bool Script => ScriptKind is not null;
    private static readonly Dictionary<Guid, string> folderIcons = new()
    {
        [AssetFolders.TimelineRoot] = "Timeline", [AssetFolders.MediaRoot] = "Library",
        [AssetFolders.EffectRoot] = "Effect", [AssetFolders.GraphRoot] = "Graph",
        [AssetFolders.ScriptRoot] = "Code", [AssetFolders.VisualRoot] = "Image",
        [AssetFolders.VideoRoot] = "Video", [AssetFolders.AudioRoot] = "Audio",
        [AssetFolders.MidiRoot] = "Midi"
    };

    public string Icon => IsFolder ? PresetSection ? "Presets" :
        folderIcons.GetValueOrDefault(Id, Expanded ? "FolderOpen" : "Folder") :
        Timeline ? "Timeline" : IsEffectGraph ? "Effect" : Graph ? "Graph" : Asset?.Kind switch
    {
        AssetKind.Audio => "Audio",
        AssetKind.Midi => "Midi",
        AssetKind.Image => "Image",
        AssetKind.Video => "Video",
        _ => ScriptKind == "Shader" ? "Shader" : "Code"
    };

    public string Tooltip => IsFolder ? $"{Name}  ·  {UiLanguage.Format("AssetItems", Count)}" : $"{Name}\n{Details}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Icon))]
    private bool expanded;
}
