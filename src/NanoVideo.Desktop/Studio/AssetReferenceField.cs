using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Studio;

internal sealed record AssetReferenceField(Guid ObjectId, string Field, string[] AcceptedTypes, Guid? AssetId, bool CanClear)
{
    public CompositionAddress? Address { get; init; }
    public Guid? InheritedFrom { get; init; }
    public bool IsOverride { get; init; }
    public bool Locked { get; init; }
    public bool RequiresAudio { get; init; }
    public AssetKind? TimelineSourceKind { get; init; }
    public bool IsInherited => InheritedFrom.HasValue && !IsOverride;
}
