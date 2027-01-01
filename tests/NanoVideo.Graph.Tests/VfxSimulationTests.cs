using NanoVideo.Core.Projects;
using NanoVideo.Core.Vfx;

namespace NanoVideo.Graph.Tests;

public sealed class VfxSimulationTests
{
    [Fact]
    public void SeekingAndRestoringSnapshotsMatchSequentialPlaybackAtFractionalTimes()
    {
        var settings = new VfxSettings
        {
            Shape = VfxShape.Circle, Extent = new(.1, .15), Burst = 5, Rate = 13.5, Seed = 42,
            Lifetime = 2.5, LifetimeSpread = .4, Velocity = new(.3, -.1), VelocitySpread = new(.2, .3),
            Drag = .3, Noise = .08, Gravity = new(0, .25), Bounds = true, TrailSeconds = .12
        };
        VfxSettings Sample(double t) => settings with { Wind = new(.2 * Math.Sin(t), 0) };
        var simulation = new VfxSimulation();
        for (var i = 0; i < 240; i++)
        {
            simulation.Seek(i * 1001d / 24000, Sample);
        }
        var saved = simulation.Capture();
        const double target = 10.1879;
        var sequential = simulation.Seek(target, Sample);
        var fresh = new VfxSimulation().Seek(target, Sample);
        Assert.NotEmpty(fresh.Particles);
        Assert.Equal(fresh.Particles, sequential.Particles);
        Assert.Equal(fresh.Trails, sequential.Trails);
        simulation.Seek(.275, Sample);
        Assert.Equal(fresh.Particles, simulation.Seek(target, Sample).Particles);
        var restored = new VfxSimulation();
        restored.Restore(saved);
        Assert.Equal(fresh.Particles, restored.Seek(target, Sample).Particles);
        Assert.Equal(fresh.Trails, restored.Seek(target, Sample).Trails);
    }

    [Theory]
    [InlineData(1, 10)]
    [InlineData(12, 120)]
    [InlineData(58, 580)]
    [InlineData(13.5, 135)]
    public void ExactEndOfRateIntervalIncludesItsLastEmission(double rate, int count)
    {
        var simulation = new VfxSimulation();
        var settings = new VfxSettings { Lifetime = 15, Rate = rate };
        var frame = simulation.Seek(10, _ => settings);
        Assert.Equal(count, frame.Particles.Length);
        Assert.Equal(10, frame.Particles[^1].Born);
    }

    [Fact]
    public void CheckpointsSkipPreviouslyComputedStepsWithoutChangingTheSamplerResult()
    {
        var simulation = new VfxSimulation();
        var calls = new List<double>();
        var settings = new VfxSettings { Rate = 7.5, Lifetime = 6, Seed = 13 };
        VfxSettings Sample(double time)
        {
            calls.Add(time);
            return settings with { Wind = new(time * .005, .1) };
        }
        Assert.Equal(0, simulation.FirstSampleTick(10));
        var expected = simulation.Seek(10, Sample);
        Assert.Equal(1201, calls.Count);
        calls.Clear();
        Assert.Equal(1081, simulation.FirstSampleTick(9.4));
        simulation.Seek(9.4, Sample);
        Assert.Equal(48, calls.Count);
        calls.Clear();
        Assert.Equal(1200, simulation.FirstSampleTick(10));
        Assert.Equal(expected.Particles, simulation.Seek(10, Sample).Particles);
        Assert.Equal(10, Assert.Single(calls));
        var recomputed = new VfxSimulation { CheckpointBudget = 0 };
        recomputed.Seek(9.4, Sample);
        Assert.Equal(expected.Particles, recomputed.Seek(10, Sample).Particles);
    }

    [Fact]
    public void ScrubReusesNearbyFullStepsWithoutChangingFractionalSamplesOrEvictingWholeSeconds()
    {
        var settings = new VfxSettings
        {
            Seed = 92, Rate = 15.25, Lifetime = 2.3, TrailSeconds = .15, Noise = .1, VelocitySpread = new(.3, .2)
        };
        VfxSettings Sample(double time) => settings with { Wind = new(.1, .02 * Math.Sin(time)) };
        var dense = new VfxSimulation();
        var reference = new VfxSimulation { CheckpointBudget = 0 };
        dense.Seek(4, Sample, default, scrubbing: true);
        Assert.Equal(241, dense.FirstSampleTick(2.4));
        var previous = dense.AdvancedSteps;
        for (var i = 0; i <= 60; i++)
        {
            var time = 3.942 + i / 60d;
            var exact = reference.Seek(time, Sample);
            var actual = dense.Seek(time, Sample, default, scrubbing: true);
            Assert.Equal(exact.Particles, actual.Particles);
            Assert.Equal(exact.Trails, actual.Trails);
            var prior = reference.Capture();
            var copied = dense.Capture();
            Assert.Equal(prior.Emitted, copied.Emitted);
            Assert.Equal(prior.RateRemainder, copied.RateRemainder);
            Assert.Equal(prior.Tick, copied.Tick);
            if (i == 0)
            {
                Assert.InRange(dense.AdvancedSteps - previous, 1, 14);
                Assert.True(dense.RestoredCheckpoints > 0);
            }
            Assert.True(dense.RetainedCheckpointBytes <= dense.CheckpointBudget);
        }
    }

    [Fact]
    public void ScrubAndFollowingFrameRetainMaskedParticlesTrailsAndFractionalEmission()
    {
        var settings = new VfxSettings
        {
            Shape = VfxShape.Mask, EmitterMask = new VfxMask(2, 2, [0, 255, 128, 0]),
            Burst = 13, Rate = 57.5, Lifetime = 1.2, LifetimeSpread = .4, Seed = 7,
            TrailSeconds = .17, Velocity = new(.23, -.12), Wind = new(.01, .01)
        };
        var scrub = new VfxSimulation();
        foreach (var index in new[] { 119, 73, 73, 74, 6, 7, 139, 140 })
        {
            var reference = new VfxSimulation();
            for (var frame = 0; frame <= index; frame++)
            {
                reference.Seek(frame / 60d, _ => settings);
            }
            var displayed = scrub.Seek(index / 60d, _ => settings);
            Assert.NotEmpty(displayed.Particles);
            Assert.NotEmpty(displayed.Trails);
            var expected = reference.Capture();
            var actual = scrub.Capture();
            Assert.Equal(expected.Tick, actual.Tick);
            Assert.Equal(expected.Emitted, actual.Emitted);
            Assert.Equal(expected.RateRemainder, actual.RateRemainder);
            Assert.Equal(expected.Particles, actual.Particles);
            Assert.Equal(expected.Trails, actual.Trails);
        }
    }

    [Fact]
    public void FastParticleCannotCrossASinglePixelObstacle()
    {
        var mask = new byte[101 * 3];
        mask[101 + 50] = 255;
        var settings = new VfxSettings
        {
            Burst = 1, Rate = 0, Origin = new(.2, .5), Velocity = new(90, 0),
            Collider = new VfxMask(101, 3, mask), Restitution = 1
        };
        var bounced = Assert.Single(new VfxSimulation().Seek(1d / 120, _ => settings).Particles);
        Assert.True(bounced.Position.X < .49);
        Assert.Equal(-90, bounced.Velocity.X, 10);
        var kill = settings with { KillOnCollision = true };
        Assert.Empty(new VfxSimulation().Seek(1d / 120, _ => kill).Particles);
    }

    [Fact]
    public void RepeatedBoundaryImpactsPreserveRemainingTravel()
    {
        var settings = new VfxSettings
        {
            Burst = 1, Rate = 0, Bounds = true, Restitution = 1, Origin = new(.75, .5), Velocity = new(300, 0)
        };
        var particle = Assert.Single(new VfxSimulation().Seek(1d / 120, _ => settings).Particles);
        Assert.Equal(.75, particle.Position.X, 8);
        Assert.Equal(-300, particle.Velocity.X, 8);
    }

    [Fact]
    public void SampledMaskAndOutlineHaveDistinctEmissionRegions()
    {
        var data = Enumerable.Repeat((byte)255, 25).ToArray();
        var mask = new VfxMask(5, 5, data);
        var settings = new VfxSettings { Burst = 512, Rate = 0, EmitterMask = mask, Shape = VfxShape.TextOutline };
        var outline = new VfxSimulation().Seek(0, _ => settings);
        static bool Interior(VfxParticle p) => p.Position is { X: >= .2 and < .8, Y: >= .2 and < .8 };
        Assert.Equal(512, outline.Particles.Length);
        Assert.DoesNotContain(outline.Particles, Interior);
        var filled = new VfxSimulation().Seek(0, _ => settings with { Shape = VfxShape.Mask });
        Assert.Contains(filled.Particles, Interior);
        var empty = settings with { EmitterMask = new VfxMask(1, 1, [0]) };
        Assert.Empty(new VfxSimulation().Seek(1, _ => empty).Particles);
    }

    [Fact]
    public void CancellationDoesNotCommitAPartialTickOrCorruptPublishedFrames()
    {
        var simulation = new VfxSimulation();
        var settings = new VfxSettings { Rate = 86, Velocity = new Vector2(.2, 0), Burst = 2 };
        var original = simulation.Seek(0, _ => settings);
        using var cancellation = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => simulation.Seek(4, t =>
        {
            if (t > 1.5)
            {
                cancellation.Cancel();
            }
            return settings;
        }, cancellation.Token));
        var recovered = simulation.Seek(4, _ => settings);
        Assert.Equal(new VfxSimulation().Seek(4, _ => settings).Particles, recovered.Particles);
        Assert.Equal(2, original.Particles.Length);
        Assert.All(original.Particles, p => Assert.Equal(settings.Origin, p.Position));
    }
}
