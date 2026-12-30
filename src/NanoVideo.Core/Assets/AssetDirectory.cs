using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Assets;

/// <summary>可跨进程和版本保存的逻辑目录，不包含媒体字节、绝对路径或宿主服务。</summary>
public sealed record AssetDirectory(AssetInfo[] Assets, Dictionary<Guid, Guid[]> Dependencies)
{
    public static AssetDirectory Empty => new([], []);
    public NamedSubclip[] Subclips { get; init; } = [];
    public AssetUsage[] Usages { get; init; } = [];
}
