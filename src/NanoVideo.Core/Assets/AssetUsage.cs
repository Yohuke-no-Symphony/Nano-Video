namespace NanoVideo.Core.Assets;

/// <summary>Location of a project reference. OwnerId identifies its file and ObjectId identifies a resource, node or timeline object.</summary>
public sealed record AssetUsage(Guid OwnerId, Guid ObjectId, string Property, Guid AssetId,
    Guid? TrackId = null, Guid? ClipId = null)
{
    public bool Suspended { get; init; }
    public Guid? OverrideId { get; init; }
}
