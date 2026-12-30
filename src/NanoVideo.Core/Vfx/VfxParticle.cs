using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Vfx;

public readonly record struct VfxParticle(long Id, Vector2 Position, Vector2 Velocity, double Born, double Lifetime,
    double Radius, double Phase);
