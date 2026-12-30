namespace NanoVideo.Core.Assets;

/// <summary>工程引用的实际挂点。OwnerId 表示所属文件，ObjectId 表示资源、节点或时间线对象。</summary>
public sealed record AssetUsage(Guid OwnerId, Guid ObjectId, string Property, Guid AssetId,
    Guid? TrackId = null, Guid? ClipId = null)
{
    public bool Suspended { get; init; }
    public Guid? OverrideId { get; init; }
}
