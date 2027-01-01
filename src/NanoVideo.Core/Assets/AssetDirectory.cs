using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Assets;

/// <summary>A logical catalog that persists across processes and versions without media bytes, absolute paths or host services.</summary>
public sealed record AssetDirectory(AssetInfo[] Assets, Dictionary<Guid, Guid[]> Dependencies)
{
    public static AssetDirectory Empty => new([], []);
    public SettingsValues Settings { get; init; } = new();
    public NamedSubclip[] Subclips { get; init; } = [];
    public AssetUsage[] Usages { get; init; } = [];
}
