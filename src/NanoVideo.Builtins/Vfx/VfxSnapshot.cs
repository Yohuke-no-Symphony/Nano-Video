namespace NanoVideo.Core.Vfx;

/// <summary>Stores only complete fixed steps. The seed and emission index identify the random sequence.</summary>
public sealed record VfxSnapshot(long Tick, long Emitted, double RateRemainder, VfxParticle[] Particles, VfxTrail[] Trails);
