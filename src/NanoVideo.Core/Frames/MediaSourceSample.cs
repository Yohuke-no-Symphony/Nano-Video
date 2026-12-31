using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Frames;

/// <summary>One active input before mixing. Generated pictures and compositions have no backing media asset.</summary>
public sealed record MediaSourceSample(Guid? TrackId, Guid? ClipId, Guid? AssetId, ClipKind? ClipKind,
    VideoTime SourceTime, double Speed, AssetMediaInfo? Media);
