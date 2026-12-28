using VisualMusic.Core.Projects;

namespace VisualMusic.Desktop.Timeline;

internal sealed record AssetTreeDrop(ProjectAsset? Asset, Guid? GraphId, string[] Paths, Guid? ClipId = null,
    Guid? LeftId = null, Guid? RightId = null);
