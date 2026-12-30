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
    public Guid? ParentId { get; } = parentId;
    public AssetFolder? Folder { get; init; }
    public ProjectAsset? Asset { get; init; }
    public ProjectResource? Resource { get; init; }
    public string? FilePath { get; init; }
    public string Extension => Timeline ? ".nvtimeline" : Graph ? ".nvgraph" :
        Script ? ScriptKind == "Shader" ? ".hlsl" : ".cs" : Path.GetExtension(FilePath ?? Name).ToLowerInvariant();
    public string? ScriptKind { get; init; }
    public bool Timeline { get; init; }
    public CompositionVariant? Variant { get; init; }
    public bool Graph { get; init; }
    public GraphKind? Kind { get; init; }
    public bool IsEffectGraph => Graph && Kind is not (GraphKind.Subgraph or GraphKind.ShaderSubgraph);
    public bool ActiveTimeline { get; init; }
    public Guid? PresetId { get; init; }
    public bool ReadOnly { get; init; }
    public bool PresetSection => ReadOnly && ParentId is null;
    public bool IsFixed => IsFolder && AssetFolders.IsFixed(Id);
    public bool Editable => !IsFixed && !ReadOnly;
    public bool Copyable => !Missing && (Editable || Graph && PresetId == Id);
    public bool CanInsert { get; init; }
    public int References { get; set; }
    public List<AssetTreeRow> ReferencedBy { get; } = [];
    public List<AssetTreeRow> Dependencies { get; } = [];
    public bool Master { get; init; }
    public bool Missing { get; init; }
    public bool MissingReference { get; set; }
    public bool HasWarning => Missing || MissingReference;
    public string Warning => UiLanguage.Get(Missing ? "Missing" : "GraphMissingReference");
    public string Details { get; init; } = "";
    public List<AssetTreeRow> Children { get; } = [];
    public int Count { get; set; }
    public Guid RootId { get; set; }
    public double Indent { get; set; }
    public bool Columns { get; private set; }
    public double TreeIndent => Columns ? 0 : Indent + (IsFolder ? 0 : 18);
    public bool ShowExpander => !Columns && IsFolder;
    public double IconSize { get; private set; } = 16;
    public bool ShowImage => IconSize > 16 && Asset?.Kind == AssetKind.Image && !Missing;

    public void Layout(bool columns, double size)
    {
        Columns = columns;
        IconSize = columns ? Math.Max(16, size) : 16;
        OnPropertyChanged(nameof(TreeIndent));
        OnPropertyChanged(nameof(ShowExpander));
        OnPropertyChanged(nameof(IconSize));
        OnPropertyChanged(nameof(ShowImage));
    }

    public bool IsFolder => Folder is not null;
    public bool IsRoot => IsFixed && ParentId is null;
    public bool Linked => Asset?.Linked == true;
    public bool Script => ScriptKind is not null;
    public string Type => IsFolder ? "Folder" : Timeline ? "Timeline" : Graph ? "Graph" :
        ScriptKind == "Shader" ? "Shader" : Script ? "Script" : Asset?.Kind.ToString() ?? Extension switch
        {
            ".nvmat" => "Material",
            ".nvstyle" => "TextStyle",
            ".hlsli" => "Include",
            var extension when ProjectResource.IsFontExtension(extension) => "Font",
            _ => "File"
        };

    public bool Matches(string type) =>
        type.Equals(Type, StringComparison.OrdinalIgnoreCase) ||
        type.Equals(Extension.TrimStart('.'), StringComparison.OrdinalIgnoreCase) ||
        type.Equals(Kind?.ToString(), StringComparison.OrdinalIgnoreCase) ||
        type.Equals("media", StringComparison.OrdinalIgnoreCase) && Asset is not null ||
        type.Equals("missing", StringComparison.OrdinalIgnoreCase) && HasWarning ||
        type.Equals("linked", StringComparison.OrdinalIgnoreCase) && Linked;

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
        var fileName = string.IsNullOrEmpty(FilePath) ? Name + Extension : Path.GetFileName(FilePath);
        return fileName.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    public IEnumerable<AssetTreeRow> DescendantsAndSelf()
    {
        yield return this;
        foreach (var row in Children.SelectMany(child => child.DescendantsAndSelf()))
        {
            yield return row;
        }
    }

    public string Icon => Type switch
    {
        "Folder" => PresetSection ? "Presets" : Expanded ? "FolderOpen" : "Folder",
        "Graph" => IsEffectGraph ? "Effect" : "Graph",
        "Script" => "Code",
        "Material" => "Effect",
        "TextStyle" or "Font" => "TextLayer",
        "Include" => "Shader",
        _ => Type
    };

    public string Summary
    {
        get
        {
            if (IsFolder)
            {
                return UiLanguage.Format("AssetItems", Count);
            }
            if (ReadOnly)
            {
                return Details;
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
            if (Master)
            {
                flags.Add(UiLanguage.Get("Master"));
            }
            if (Asset is not null)
            {
                flags.Add(UiLanguage.Get(Linked ? "Linked" : "AssetCopy"));
            }
            if (References > 0 || Script)
            {
                flags.Add(UiLanguage.Format("ProjectReferenceCount", References));
            }
            return flags.Count == 0 ? Details : string.Join("  ·  ", flags);
        }
    }

    public string Tooltip => string.Join('\n', new[] { Name, Summary, Details }
        .Where(value => !string.IsNullOrEmpty(value)).Distinct());

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Icon))]
    private bool expanded;
}
