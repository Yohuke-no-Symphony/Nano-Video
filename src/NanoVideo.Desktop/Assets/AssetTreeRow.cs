using CommunityToolkit.Mvvm.ComponentModel;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

internal sealed partial class AssetTreeRow(Guid id, string name, Guid? parentId) : ObservableObject
{
    public Guid Id { get; } = id;
    public string Name { get; } = name;
    public string DisplayName => Display(Name);
    internal bool ShowFileExtensions
    {
        get;
        set
        {
            if (SetProperty(ref field, value))
            {
                OnPropertyChanged(nameof(DisplayName));
            }
        }
    } = true;

    internal string Display(string label) => IsFolder || PresetId.HasValue || Origin is not null || Asset?.Alias is not null
        ? label : AssetNames.Display(label, Extension, ShowFileExtensions, (Graph || Timeline) && label == Name);

    public Guid? ParentId { get; } = parentId;
    public AssetFolder? Folder { get; init; }
    public ProjectAsset? Asset { get; init; }
    public ProjectResource? Resource { get; init; }
    public PluginTypeInfo? PluginType { get; init; }
    public string? FilePath { get; init; }
    public string Extension => Timeline ? ".nvtimeline" : Graph ? ".nvgraph" :
        Script ? ScriptKind == "Shader" ? ".hlsl" : ".cs" : Resource?.Extension ?? Path.GetExtension(FilePath ?? Name).ToLowerInvariant();
    public string? ScriptKind { get; init; }
    public bool Timeline { get; init; }
    public CompositionVariant? Variant { get; init; }
    public bool Graph { get; init; }
    public GraphKind? Kind { get; init; }
    public bool IsEffectGraph { get; init; }
    public bool ActiveTimeline { get; init; }
    public Guid? PresetId { get; init; }
    public bool ReadOnly { get; init; }
    public bool PresetSection => ReadOnly && ParentId is null;
    public bool IsFixed => IsFolder && AssetFolders.IsFixed(Id);
    public bool Editable => !IsFixed && !ReadOnly;
    public bool Movable => Editable;
    public bool IsRigMask { get; init; }
    public bool Copyable => !Missing && (Editable || Graph && PresetId == Id);
    public bool CanInsert { get; init; }
    public int References { get; set; }
    public List<AssetTreeRow> ReferencedBy { get; } = [];
    public List<AssetTreeRow> Dependencies { get; } = [];
    public bool Missing { get; init; }
    public bool MissingReference { get; set; }
    public bool HasWarning => Missing || MissingReference;
    public string Warning => UiLanguage.Get(Missing ? "Missing" : "GraphMissingReference");
    public string Details { get; init; } = "";
    public List<AssetTreeRow> Children { get; } = [];
    public int Count { get; set; }
    public Guid RootId { get; set; }
    public double Indent { get; set; }
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(TreeIndent), nameof(ShowExpander))]
    private bool columns;

    public AssetOrigin? Origin => Asset?.Origin ?? Resource?.Origin;
    public Guid? ParentAssetId => PluginType is null ? Origin?.ParentId : ParentId;
    public bool HasOutputs => !IsFolder && Children.Count != 0;
    public double TreeIndent => Columns ? ParentAssetId.HasValue ? 36 : 0 : Indent + (ShowExpander ? 0 : 18);
    public bool ShowExpander => HasOutputs || !Columns && IsFolder;
    internal void NotifyOutputsChanged()
    {
        OnPropertyChanged(nameof(HasOutputs));
        OnPropertyChanged(nameof(ShowExpander));
        OnPropertyChanged(nameof(TreeIndent));
    }
    public Func<int, CancellationToken, Task<byte[]>>? Preview { get; init; }

    public bool IsFolder => Folder is not null;
    public bool IsRoot => IsFixed && ParentId is null;
    public bool Script => ScriptKind is not null;
    public string Type => PluginType is not null ? "PluginType" : IsFolder ? "Folder" : Timeline ? "Timeline" : Graph ? "Graph" :
        ScriptKind == "Shader" ? "Shader" : Script ? "Script" : Asset?.Kind.ToString() ?? ResourceType(Extension);

    internal static string ResourceType(string extension) => extension switch
    {
        ".nvasset" => "DataAsset",
        ".nvmat" => "Material",
        ".nvstyle" => "TextStyle",
        ".nvrig" => "Rig",
        ".nvpose" => "RigPose",
        ".nvanim" => "RigAnimation",
        ".nvcontroller" => "RigAnimator",
        ".hlsli" => "Include",
        _ when ProjectResource.IsFontExtension(extension) => "Font",
        _ => "File"
    };

    public bool Matches(string type) =>
        type.Equals(Type, StringComparison.OrdinalIgnoreCase) ||
        type.Equals(Extension.TrimStart('.'), StringComparison.OrdinalIgnoreCase) ||
        type.Equals(Kind?.ToString(), StringComparison.OrdinalIgnoreCase) ||
        type.Equals("RigPose", StringComparison.OrdinalIgnoreCase) && Resource is { } resource && RigResources.IsPose(resource) ||
        type.Equals("SubAsset", StringComparison.OrdinalIgnoreCase) && ParentAssetId.HasValue ||
        type.Equals("DataAsset", StringComparison.OrdinalIgnoreCase) && Type is "RigAnimation" or "RigAnimator" ||
        type.Equals("media", StringComparison.OrdinalIgnoreCase) && Asset is not null ||
        type.Equals("missing", StringComparison.OrdinalIgnoreCase) && HasWarning;

    public bool MatchesName(string term)
    {
        if (Name.Contains(term, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        if (IsFolder || ReadOnly)
        {
            return false;
        }
        var fileName = Resource?.Name ?? (string.IsNullOrEmpty(FilePath) ? Name + Extension : Path.GetFileName(FilePath));
        return fileName.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    public IEnumerable<AssetTreeRow> DescendantsAndSelf(bool includeTypes = false)
    {
        yield return this;
        foreach (var row in Children.Where(child => includeTypes || child.PluginType is null)
            .SelectMany(child => child.DescendantsAndSelf(includeTypes)))
        {
            yield return row;
        }
    }

    public string? CustomIcon { get; init; }
    public string Icon => CustomIcon ?? this switch
    {
        { IsFolder: true } => PresetSection ? "Presets" : Expanded ? "FolderOpen" : "Folder",
        { Graph: true } => AssetIcons.Graph(Kind),
        { ScriptKind: { } kind } => AssetIcons.Script(kind),
        { Asset: { } media } => AssetIcons.Media(media),
        _ => Type
    };

    public string Status
    {
        get
        {
            if (IsFolder)
            {
                return UiLanguage.Format("AssetItems", Count);
            }
            var flags = new List<string>();
            if (HasWarning)
            {
                flags.Add(Warning);
            }
            if (ActiveTimeline)
            {
                flags.Add(UiLanguage.Get("CurrentTimeline"));
            }
            if (References > 0)
            {
                flags.Add(UiLanguage.Format("ProjectReferenceCount", References));
            }
            return string.Join("  ·  ", flags);
        }
    }

    public string Summary => Status is { Length: > 0 } status ? status : Details;

    public string Tooltip => string.Join('\n', new[] { Name, Summary, Details }
        .Where(value => !string.IsNullOrEmpty(value)).Distinct());

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Icon))]
    private bool expanded;

    [ObservableProperty]
    private bool isPinged;
}
