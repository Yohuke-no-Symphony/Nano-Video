using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Desktop.Timeline;

internal sealed record AssetTreeDrop(ProjectAsset[]? Media, Guid? GraphId, string[] Paths, Guid? ClipId = null,
    Guid? LeftId = null, Guid? RightId = null, Guid? CompositionId = null, Guid? ResourceId = null,
    SourceSelection? Source = null, SourcePlacement Mode = SourcePlacement.Place, Guid? ComponentScriptId = null,
    EffectRole? Edge = null);
