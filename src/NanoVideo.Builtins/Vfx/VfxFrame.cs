using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Vfx;

/// <summary>An independent copy for drawing. Interactive preview may omit visual details without changing the simulation.</summary>
public sealed record VfxFrame(VideoTime Seconds, VfxSettings Settings, VfxParticle[] Particles, VfxTrail[] Trails);
