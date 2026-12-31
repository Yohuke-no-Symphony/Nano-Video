using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Assets;

public sealed record EventMarker(VideoTime Time, string Text, int Track);
