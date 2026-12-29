using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Timeline;

internal sealed record AssetTreeDrop(ProjectAsset[]? Media, Guid? GraphId, string[] Paths, Guid? ClipId = null,
    Guid? LeftId = null, Guid? RightId = null, Guid? CompositionId = null, Guid? ResourceId = null);
