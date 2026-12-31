using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Vfx;

public readonly record struct VfxTrail(long Id, Vector2 From, Vector2 To, VideoTime EndTime);
