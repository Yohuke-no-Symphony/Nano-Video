namespace NanoVideo.Core.Vfx;

/// <summary>An independent copy for drawing. Interactive preview may omit visual details without changing the simulation.</summary>
public sealed record VfxFrame(double Seconds, VfxSettings Settings, VfxParticle[] Particles, VfxTrail[] Trails);
