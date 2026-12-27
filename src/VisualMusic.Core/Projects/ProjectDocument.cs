using System.Collections.Immutable;

namespace VisualMusic.Core.Projects;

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
    public int FormatVersion { get; init; } = CURRENT_VERSION;
    public string Name { get; init; }
    public int Width { get; }
    public int Height { get; }
    public FrameRate FrameRate { get; }
    public ProjectAsset[] Assets { get; init; } = [];
    public ScriptAsset[] Scripts { get; init; } = [];
    public AssetFolder[] Folders { get; init; } = [];
    public ImmutableDictionary<Guid, Guid> AssetFolderIds { get; init; } = ImmutableDictionary<Guid, Guid>.Empty;
    public ImmutableDictionary<Guid, Guid> ScriptFolderIds { get; init; } = ImmutableDictionary<Guid, Guid>.Empty;
    public Guid? MasterId { get; init; }
    public Graph.NodeGraph? Graph { get; init; }
    public SceneDefinition[] Scenes { get; init; } = [];
    public ExportSettings Export { get; init; } = new();

    public static ProjectDocument CreateDefault(string name)
    {
        return new(name, 1920, 1080, new(60));
    }
}
