using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Timeline;

namespace NanoVideo.Desktop.Music;

internal sealed record MusicEditSnapshot(MusicController[] Controllers, Guid? Selected, Guid? AssetId,
    VideoTime Position, TimelineRange? Range = null);
