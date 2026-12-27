using CommunityToolkit.Mvvm.ComponentModel;
using VisualMusic.Core.Projects;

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
    public bool IsRoot => Folder?.IsRoot == true;
    public bool Linked => Asset?.Linked == true;
    public bool Script => ScriptKind is not null;
    public string Icon => IsFolder ? Expanded ? "FolderOpen" : "Folder" : Timeline ? "Timeline" : Graph ? "Graph" : Asset?.Kind switch
    {
        AssetKind.Audio => "Audio",
        AssetKind.Midi => "Midi",
        AssetKind.Image => "Image",
        _ => ScriptKind == "Shader" ? "Shader" : "Code"
    };

    public string Tooltip => IsFolder ? $"{Name}  ·  {Count} 项" : $"{Name}\n{Details}";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Icon))]
    private bool expanded;
}
