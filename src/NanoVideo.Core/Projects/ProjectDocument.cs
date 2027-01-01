using System.Collections.Immutable;

namespace NanoVideo.Core.Projects;

public sealed record ProjectDocument
{
    public ProjectDocument(string name, int width, int height, FrameRate frameRate)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentNullException.ThrowIfNull(frameRate);

        Name = name;
        Width = width;
        Height = height;
        FrameRate = frameRate;
    }

    public const int CURRENT_VERSION = 1;
    [System.Text.Json.Serialization.JsonIgnore]
    public TimelineSequence Sequence { get; init; } = new();
    // Preserve the logical directory before pruning dependencies for a frozen version.
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public NanoVideo.Core.Assets.AssetDirectory? FrozenAssets { get; init; }
    public int FormatVersion { get; init; } = CURRENT_VERSION;
    public string Name { get; init; }
    public ProjectDefaults Defaults { get; init; } = new();
    public SettingsValues Settings { get; init; } = new();
    public string ScriptNamespace { get; init; } = ScriptClassSource.DEFAULT_NAMESPACE;
    public int Width { get; init; }
    public int Height { get; init; }
    public FrameRate FrameRate { get; init; }
    public ProjectAsset[] Assets { get; init; } = [];
    public NamedSubclip[] Subclips { get; init; } = [];
    public ProjectResource[] Resources { get; init; } = [];
    public ScriptAsset[] Scripts { get; init; } = [];
    public AssetFolder[] Folders { get; init; } = [];
    public ImmutableDictionary<Guid, Guid> AssetFolderIds { get; init; } = ImmutableDictionary<Guid, Guid>.Empty;
    public ImmutableDictionary<Guid, Guid> ScriptFolderIds { get; init; } = ImmutableDictionary<Guid, Guid>.Empty;
    public Guid TimelineId { get; init; }
    public string TimelineName { get; init; } = "";
    public TimelineDocument[] Timelines { get; init; } = [];
    public Graph.GraphAsset[] Graphs { get; init; } = [];
    public FileReference[] TimelineFiles { get; init; } = [];
    public FileReference[] GraphFiles { get; init; } = [];
    public VideoRange Range { get; init; } = new();
    [System.Text.Json.Serialization.JsonIgnore]
    public Graph.NodeGraph? Graph { get; init; }
    public ExportSettings Export { get; init; } = new();

    public static ProjectDocument CreateDefault(string name)
    {
        return new(name, 1920, 1080, new(60));
    }
}
