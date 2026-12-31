using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Vfx;

/// <summary>Graph evaluation at one simulation instant. Position and velocity are normalized by canvas dimensions. Radius uses the shorter side.</summary>
public sealed record VfxSettings
{
    public VfxShape Shape { get; init; }
    public Vector2 Origin { get; init; } = new(.5, .5);
    public Vector2 Extent { get; init; } = new(.5, .5);
    public VfxMask? EmitterMask { get; init; }
    public Func<double, VfxEmission?>? Content { get; init; }
    public int Seed { get; init; }
    public int Capacity { get; init; } = 4096;
    public double Rate { get; init; } = 30;
    public int Burst { get; init; }
    public int Triggered { get; init; }
    public VideoTime Lifetime { get; init; } = 3;
    public VideoTime LifetimeSpread { get; init; }
    public Vector2 Velocity { get; init; }
    public Vector2 VelocitySpread { get; init; }
    public double Radius { get; init; } = .004;
    public double RadiusSpread { get; init; }
    public Vector2 Gravity { get; init; }
    public Vector2 Wind { get; init; }
    public double Drag { get; init; }
    public double Noise { get; init; }
    public double Frequency { get; init; } = 1;
    public Func<VfxParticle, Vector2>? Force { get; init; }
    public bool Bounds { get; init; }
    public VfxMask? Collider { get; init; }
    public double Restitution { get; init; } = 1;
    public bool KillOnCollision { get; init; }
    public VideoTime TrailSeconds { get; init; }
    public double EndScale { get; init; } = 1;
    public uint Color { get; init; } = 0xFFFFFFFF;
    public uint EndColor { get; init; } = 0x00FFFFFF;
    public double Glow { get; init; }
    public double Twinkle { get; init; }
    public Guid? TextureId { get; init; }
    public MaterialInstance? Material { get; init; }

    internal void Validate()
    {
        if (!Enum.IsDefined(Shape) || !Origin.IsFinite || !Extent.IsFinite || !Velocity.IsFinite ||
            !VelocitySpread.IsFinite || !Gravity.IsFinite || !Wind.IsFinite || Capacity < 0 ||
            Rate < 0 || Burst < 0 || Triggered < 0 || Lifetime <= 0 || LifetimeSpread < 0 ||
            Radius < 0 || RadiusSpread < 0 || Drag < 0 || Restitution is < 0 or > 1 || TrailSeconds < 0 ||
            EndScale < 0 || Glow < 0 || !double.IsFinite(Rate + Lifetime + LifetimeSpread + Radius +
                RadiusSpread + Drag + Noise + Frequency + Restitution + TrailSeconds + EndScale + Glow + Twinkle))
        {
            throw new ArgumentOutOfRangeException(nameof(VfxSettings));
        }
    }
}
