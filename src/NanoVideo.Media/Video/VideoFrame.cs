using NanoVideo.Core.Projects;

namespace NanoVideo.Media;

/// <summary>Read-only frame snapshot in presentation order with straight-alpha BGRA8888 pixels.</summary>
public sealed record VideoFrame(int Width, int Height, VideoTime Seconds, byte[] Bgra);
