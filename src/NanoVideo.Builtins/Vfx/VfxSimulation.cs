using System.Runtime.CompilerServices;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Vfx;

/// <summary>A 2D particle simulation independent of output frame rate and preview size. Each graph instance owns a simulator.</summary>
public sealed class VfxSimulation : IComponentState<VfxSnapshot>
{
    public const int STEPS_PER_SECOND = 120;
    private const double STEP = 1d / STEPS_PER_SECOND;
    private const int SCRUB_INTERVAL = STEPS_PER_SECOND / 8;
    private ComponentHistory<VfxSimulation, VfxSnapshot>? checkpoints;
    private List<VfxParticle> particles = [];
    private List<VfxParticle> scratch = [];
    private List<VfxTrail> trails = [];
    private List<VfxTrail> segments = [];
    private long tick = -1;
    private long emitted;
    private double rateRemainder;

    /// <summary>Bounds reclaimable snapshots in memory while preserving the renderable frame range, particle count and simulation precision.</summary>
    public long CheckpointBudget { get; init; } = 16 * 1024 * 1024;
    public long RetainedCheckpointBytes => checkpoints?.RetainedBytes ?? 0;
    public long AdvancedSteps { get; private set; }
    public long RestoredCheckpoints { get; private set; }

    public VfxSnapshot Capture() => new(tick, emitted, rateRemainder, [.. particles], [.. trails]);

    public void Reset()
    {
        checkpoints?.Clear();
        Rewind(null);
    }

    public void Restore(VfxSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Tick < -1 || snapshot.Emitted < 0 || !double.IsFinite(snapshot.RateRemainder) ||
            snapshot.RateRemainder is < 0 or >= STEPS_PER_SECOND || snapshot.Particles.Any(p =>
                !p.Position.IsFinite || !p.Velocity.IsFinite || p.Id < 0 || p.Id >= snapshot.Emitted ||
                p.Lifetime <= 0 || !double.IsFinite(p.Lifetime + p.Born + p.Phase + p.Radius)))
        {
            throw new ArgumentException(nameof(snapshot));
        }
        Reset();
        Rewind(snapshot);
    }

    private void Rewind(VfxSnapshot? state)
    {
        tick = state?.Tick ?? -1;
        emitted = state?.Emitted ?? 0;
        rateRemainder = state?.RateRemainder ?? 0;
        particles.Clear();
        trails.Clear();
        if (state is not null)
        {
            particles.AddRange(state.Particles);
            trails.AddRange(state.Trails);
        }
    }

    private static long Bytes(int count, int segments) =>
        128L + (long)count * Unsafe.SizeOf<VfxParticle>() + (long)segments * Unsafe.SizeOf<VfxTrail>();

    private void Save(bool intermediate)
    {
        var bytes = Bytes(particles.Count, trails.Count);
        // Keep at least half the budget available for whole seconds. A hot snapshot must
        // never evict a long-range point just because the playhead reversed direction.
        if (bytes <= CheckpointBudget && (!intermediate || bytes <= CheckpointBudget / 2 - RetainedCheckpointBytes))
        {
            checkpoints ??= new(CheckpointBudget);
            checkpoints.Capture(this, tick, this, bytes);
        }
    }

    private static long TickAt(VideoTime seconds)
    {
        if (seconds < 0 || !double.IsFinite(seconds))
        {
            throw new ArgumentOutOfRangeException(nameof(seconds));
        }
        return checked((long)Math.Floor(Math.BitIncrement(seconds * STEPS_PER_SECOND)));
    }

    private VfxSnapshot? Checkpoint(long target)
    {
        var saved = checkpoints?.Find(this, target);
        return saved is { } candidate && (target < tick || candidate.Tick > tick) ? candidate.State : null;
    }

    /// <summary>Earliest full step needed by the next Seek. Callers can prefetch script history without replaying from zero.</summary>
    public long FirstSampleTick(VideoTime seconds)
    {
        var target = TickAt(seconds);
        var basis = Checkpoint(target)?.Tick ?? (target < tick ? -1 : tick);
        return basis < target ? basis + 1 : target;
    }

    /// <summary>Sample historical parameters at simulation time. Use fractional final steps only for drawing to preserve the next full step's starting state.</summary>
    public VfxFrame Seek(VideoTime seconds, Func<double, VfxSettings> sample, CancellationToken token = default) =>
        Seek(seconds, sample, token, false);

    /// <summary>Scrubbing can retain more complete steps near the target within the same memory budget.</summary>
    public VfxFrame Seek(VideoTime seconds, Func<double, VfxSettings> sample, CancellationToken token, bool scrubbing)
    {
        var target = TickAt(seconds);
        token.ThrowIfCancellationRequested();
        var earlier = Checkpoint(target);
        if (target < tick || earlier is not null)
        {
            Rewind(earlier);
            if (earlier is not null)
            {
                RestoredCheckpoints++;
            }
        }
        VfxSettings? settings = null;
        while (tick < target)
        {
            token.ThrowIfCancellationRequested();
            var time = (tick + 1) / (double)STEPS_PER_SECOND;
            settings = sample(time);
            var next = Advance(time, tick < 0 ? 0 : STEP, settings, token);
            token.ThrowIfCancellationRequested();
            tick++;
            AdvancedSteps++;
            emitted = next.Emitted;
            rateRemainder = next.RateRemainder;
            (particles, scratch) = (scratch, particles);
            (trails, segments) = (segments, trails);
            var regular = tick % STEPS_PER_SECOND == 0;
            if (regular || scrubbing && target - tick < STEPS_PER_SECOND && tick % SCRUB_INTERVAL == 0)
            {
                Save(!regular);
            }
        }
        var remaining = seconds - tick / (double)STEPS_PER_SECOND;
        if (remaining > 0)
        {
            settings = sample(seconds);
            Advance(seconds, remaining, settings, token);
            token.ThrowIfCancellationRequested();
            return new(seconds, settings, [.. scratch], [.. segments]);
        }
        settings ??= sample(seconds);
        return new(seconds, settings, [.. particles], [.. trails]);
    }

    // A single cold seek may run millions of particle updates before the JIT promotes this loop.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private (long Emitted, double RateRemainder) Advance(double time, double dt, VfxSettings settings, CancellationToken token)
    {
        settings.Validate();
        scratch.Clear();
        segments.Clear();
        if (settings.TrailSeconds > 0)
        {
            foreach (var segment in trails)
            {
                if (segment.EndTime > time - settings.TrailSeconds)
                {
                    segments.Add(segment);
                }
            }
        }
        var damping = Math.Exp(-settings.Drag * dt);
        foreach (var particle in particles)
        {
            token.ThrowIfCancellationRequested();
            if (time - particle.Born >= particle.Lifetime || scratch.Count == settings.Capacity)
            {
                continue;
            }
            var force = settings.Gravity + settings.Wind;
            if (settings.Noise != 0)
            {
                var phase = time * settings.Frequency * Math.Tau + particle.Phase;
                force += new Vector2(Math.Sin(phase), Math.Cos(phase * .73)) * settings.Noise;
            }
            if (settings.Force is not null)
            {
                force += settings.Force(particle);
            }
            var velocity = (particle.Velocity + force * dt) * damping;
            var position = particle.Position;
            var end = position + velocity * dt;
            if (!velocity.IsFinite || !end.IsFinite)
            {
                throw new ArithmeticException(nameof(VfxSettings.Force));
            }
            if (!settings.Bounds && settings.Collider is null)
            {
                position = end;
            }
            else if (!Move(settings, dt, ref position, ref velocity, token))
            {
                continue;
            }
            scratch.Add(particle with { Position = position, Velocity = velocity });
            if (settings.TrailSeconds > 0 && position != particle.Position)
            {
                segments.Add(new(particle.Id, particle.Position, position, time));
            }
        }

        // Accumulate the emission rate as an integer numerator. Repeatedly adding 1/120 can lose one particle at whole seconds.
        var total = rateRemainder + settings.Rate * (dt == STEP ? 1 : dt * STEPS_PER_SECOND);
        var scheduled = checked((long)Math.Floor(Math.BitIncrement(total / STEPS_PER_SECOND)));
        var requested = checked(scheduled + (tick == -1 ? settings.Burst : 0) + settings.Triggered);
        var count = Math.Min(settings.Capacity - scratch.Count, requested);
        var content = count > 0 ? settings.Content?.Invoke(time) : null;
        for (long i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            Emit(settings, time, checked(emitted + i), content);
        }
        return (checked(emitted + requested), Math.Max(0, total - scheduled * (double)STEPS_PER_SECOND));
    }

    private static bool Move(VfxSettings s, double dt, ref Vector2 position, ref Vector2 velocity, CancellationToken token)
    {
        while (dt > 0)
        {
            var travel = velocity * dt;
            var fraction = 1d;
            Vector2 normal = default;
            if (s.Bounds)
            {
                var end = position + travel;
                if (end.X < 0 && travel.X < 0 || end.X > 1 && travel.X > 0)
                {
                    fraction = Math.Clamp(((travel.X > 0 ? 1d : 0) - position.X) / travel.X, 0, 1);
                    normal = new(1, 0);
                }
                if (end.Y < 0 && travel.Y < 0 || end.Y > 1 && travel.Y > 0)
                {
                    var y = Math.Clamp(((travel.Y > 0 ? 1d : 0) - position.Y) / travel.Y, 0, 1);
                    if (y < fraction)
                    {
                        fraction = y;
                        normal = new(0, 1);
                    }
                }
            }
            if (s.Collider is not null && s.Collider.Hit(position, travel, out var hit, out var n) && hit <= fraction)
            {
                if (n == default)
                {
                    return false;
                }
                fraction = Math.Max(0, hit);
                normal = n;
                // Move the particle just outside the hit pixel before bouncing to avoid hitting the same cell again through rounding.
                position += normal * 1e-12;
            }
            position += travel * fraction;
            if (normal == default)
            {
                return true;
            }
            if (s.KillOnCollision)
            {
                return false;
            }
            token.ThrowIfCancellationRequested();
            var projection = velocity.X * normal.X + velocity.Y * normal.Y;
            velocity -= normal * ((1 + s.Restitution) * projection);
            dt *= 1 - fraction;
        }
        return true;
    }

    private void Emit(VfxSettings s, double time, long id, VfxEmission? content)
    {
        // SplitMix64 selects a stream by emission index so seeking backward or removing other particles preserves each random sequence.
        var stream = unchecked((ulong)id * 0xD2B74407B1CE6E93UL + (uint)s.Seed);
        double Random()
        {
            var value = unchecked(stream += 0x9E3779B97F4A7C15UL);
            value = unchecked((value ^ value >> 30) * 0xBF58476D1CE4E5B9UL);
            value = unchecked((value ^ value >> 27) * 0x94D049BB133111EBUL);
            return ((value ^ value >> 31) >> 11) * (1d / 9007199254740992d);
        }

        double Signed() => 2 * Random() - 1;
        var origin = s.Origin;
        switch (s.Shape)
        {
            case VfxShape.Rectangle:
                origin += s.Extent * new Vector2(Signed(), Signed());
                break;
            case VfxShape.Circle:
                var angle = Math.Tau * Random();
                origin += s.Extent * new Vector2(Math.Cos(angle), Math.Sin(angle)) * Math.Sqrt(Random());
                break;
            case VfxShape.TextOutline:
            case VfxShape.Mask:
                var mask = content?.Mask ?? s.EmitterMask;
                if (mask?.Sample(Random(), Random(), Random(), s.Shape == VfxShape.TextOutline) is not { } point)
                {
                    return;
                }
                point = content?.Transform?.Invoke(point) ?? point;
                origin += s.Extent * (2 * point - new Vector2(1, 1));
                break;
        }
        var lifetime = s.Lifetime + s.LifetimeSpread * Signed();
        var radius = s.Radius + s.RadiusSpread * Signed();
        if (lifetime <= 0 || radius <= 0)
        {
            return;
        }
        var velocity = s.Velocity + s.VelocitySpread * new Vector2(Signed(), Signed());
        scratch.Add(new(id, origin, velocity, time, lifetime, radius, Random() * Math.Tau));
    }
}
