using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Rendering;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PreviewSchedulerTests
{
    [Theory]
    [InlineData(0, 60)]
    [InlineData(15, 15)]
    [InlineData(24, 24)]
    [InlineData(25, 25)]
    [InlineData(30, 30)]
    [InlineData(50, 50)]
    [InlineData(60, 60)]
    public void OneSecondRequestsEachExpectedSourceFrameExactlyOnce(int limit, int expected)
    {
        var scheduler = new PreviewScheduler();
        var cadence = PreviewCadence.Create(new(60), limit, 3, 1);
        Assert.True(scheduler.Configure(cadence, true));
        var frames = new List<long>();
        for (var tick = 0; tick < 240; tick++)
        {
            var time = tick / 240d;
            var plan = scheduler.Select(time, PreviewQuality.Full, false, false, 0, out _);
            if (plan is not { } request)
            {
                continue;
            }
            Assert.Equal(frames.Count / (double)expected, request.Slot.Seconds, 10);
            Assert.Equal(1, request.OutputDivisor);
            Assert.False(request.Simplified);
            frames.Add(request.SourceFrame);
        }
        Assert.Equal(Enumerable.Range(0, expected).Select(i => 60L * i / expected), frames);
    }

    [Fact]
    public void SparsePreloadTargetsTheNextVisibleFrameAndStaysWithinTheRange()
    {
        var slow = PreviewCadence.Create(new(60), 15, .7, .3);
        Assert.Equal(1, slow.Horizon(0));
        Assert.Equal(4L, slow.NextSourceFrame(0));
        Assert.Equal(16L, slow.NextSourceFrame(3));
        Assert.Null(slow.NextSourceFrame(4));
        var capped = PreviewCadence.Create(new(60), 24, 0, 2);
        Assert.Equal(2L, capped.NextSourceFrame(0));
        Assert.Equal(5L, capped.NextSourceFrame(1));
        Assert.Equal(7L, capped.NextSourceFrame(2));
        Assert.Null(capped.NextSourceFrame(47));
        var fast = PreviewCadence.Create(new(120), 60, 0, 2);
        Assert.Equal(3, fast.Horizon(0));
        Assert.Equal(3, fast.Horizon(.017) - fast.SlotAt(.017));
        var normal = PreviewCadence.Create(new(60), 0, 0, 2);
        Assert.Null(normal.NextSourceFrame(0));
        Assert.Equal(3, normal.Horizon(0));
    }

    [Fact]
    public void AudioClockCanRefillTheLeadBeforeTheNextUiTickWithoutConsumingTheTick()
    {
        var scheduler = new PreviewScheduler();
        scheduler.Configure(PreviewCadence.Create(new(60), 0, 0, 1), true);
        for (var i = 0; i <= 6; i++)
        {
            Assert.Equal(i, scheduler.Select(0, PreviewQuality.Full, false, false, 0, out _)?.Slot.Index);
        }
        Assert.False(scheduler.NeedsRefill(0));
        Assert.True(scheduler.NeedsRefill(.019));
        var refill = scheduler.Select(.019, PreviewQuality.Full, false, false, 0, out var updated, refill: true);
        Assert.Equal(7, refill?.Slot.Index);
        Assert.False(updated);
        Assert.Equal(0, scheduler.Due);
        Assert.False(scheduler.NeedsRefill(.019));
        Assert.Null(scheduler.Select(.019, PreviewQuality.Full, false, false, 0, out var tick));
        Assert.True(tick);
        Assert.Equal(1, scheduler.Due);
    }

    [Fact]
    public void FullPlaybackCanAbsorbAFrameTakingLongerThanTheInitialQueue()
    {
        var scheduler = new PreviewScheduler();
        scheduler.Configure(PreviewCadence.Create(new(60), 0, 0, 1), true);
        for (var index = 0; index <= 6; index++)
        {
            var plan = scheduler.Select(0, PreviewQuality.Full, false, false, 0, out _, priming: index <= 3);
            Assert.Equal(index, plan?.SourceFrame);
            if (index == 3)
            {
                Assert.False(scheduler.NeedsRefill(0));
            }
        }
        Assert.False(scheduler.NeedsRefill(0));
        Assert.Null(scheduler.Select(0, PreviewQuality.Full, false, false, 0, out _));
        // A 65 ms stall fits within the lead. Continue without skipping any history.
        Assert.True(scheduler.NeedsRefill(.065));
        Assert.Equal(7, scheduler.Select(.065, PreviewQuality.Full, false, false, 0, out _)?.SourceFrame);
        scheduler.Invalidate();
        Assert.Equal(58, scheduler.Select(.97, PreviewQuality.Full, false, false, 0, out _)?.SourceFrame);
        Assert.Equal(59, scheduler.Select(.97, PreviewQuality.Full, false, false, 0, out _)?.SourceFrame);
        Assert.False(scheduler.NeedsRefill(.97));
    }

    [Theory]
    [InlineData(0, false, false, false)]
    [InlineData(0, true, false, true)]
    [InlineData(0, false, true, true)]
    [InlineData(30, false, false, true)]
    public void ReducedScrubSimplifiedAndLimitedPlaybackKeepOneBatch(int limit, bool scrub, bool simplified, bool full)
    {
        var scheduler = new PreviewScheduler();
        scheduler.Configure(PreviewCadence.Create(new(60), limit, 0, 2), true);
        var quality = full ? PreviewQuality.Full : PreviewQuality.Half;
        for (var index = 0; index <= 3; index++)
        {
            var plan = scheduler.Select(0, quality, scrub, simplified, 0, out _);
            Assert.Equal(index, plan?.Slot.Index);
        }
        Assert.False(scheduler.NeedsRefill(0));
        Assert.Null(scheduler.Select(0, quality, scrub, simplified, 0, out _));
    }

    [Fact]
    public void SwitchingCadenceNeverChangesTimelineTimeOrPrecisePausedFrame()
    {
        var scheduler = new PreviewScheduler();
        var timeline = new FrameRate(60);
        var capped = PreviewCadence.Create(timeline, 30, .7, 1 - .7);
        scheduler.Configure(capped, true);
        var last = scheduler.Select(.299, PreviewQuality.Half, false, false, 0, out _);
        Assert.Equal(16, last!.Value.SourceFrame);
        Assert.Equal(2, last.Value.OutputDivisor);
        Assert.False(scheduler.NeedsRefill(.299));
        Assert.True(scheduler.Configure(PreviewCadence.Create(timeline, 24, .7, 1 - .7), true));
        Assert.Equal(17, scheduler.Select(.299, PreviewQuality.Half, false, false, 0, out _)!.Value.SourceFrame);
        Assert.True(scheduler.Configure(PreviewCadence.Create(timeline, 0, .7, 1 - .7), false));
        var paused = scheduler.Select(.299, PreviewQuality.Half, false, false, 0, out _);
        Assert.Equal(17, paused!.Value.SourceFrame);
        Assert.Equal(2, paused.Value.OutputDivisor);
        Assert.False(scheduler.Limited);
    }

    [Theory]
    [InlineData((int)PreviewQuality.Quarter, 4)]
    [InlineData((int)PreviewQuality.Half, 2)]
    [InlineData((int)PreviewQuality.Auto, 1)]
    public void ReleasingTheSameFrameRestoresDetailAtTheSelectedScale(int option, int expected)
    {
        var quality = (PreviewQuality)option;
        var scheduler = new PreviewScheduler();
        scheduler.Configure(PreviewCadence.Create(new(60), 0, 0, 1), false);
        var move = scheduler.Select(.25, quality, true, true, 0, out _)!.Value;
        Assert.False(move.Adaptive);
        var stop = scheduler.Select(.25, quality, false, false, 0, out _)!.Value;
        Assert.Equal(move.SourceFrame, stop.SourceFrame);
        Assert.False(stop.Simplified);
        Assert.True(stop.Exact);
        Assert.Equal(expected, stop.OutputDivisor);
        Assert.Null(scheduler.Select(.25, quality, false, false, 0, out _));
    }

    [Fact]
    public void FullScrubReusesTheSameExactFrameAndChangesDirectionWithoutAQualityReset()
    {
        var scheduler = new PreviewScheduler();
        scheduler.Configure(PreviewCadence.Create(new(60), 0, 0, 4), false);
        var forward = scheduler.Select(119d / 60, PreviewQuality.Full, true, false, 0, out _)!.Value;
        var reverse = scheduler.Select(73d / 60, PreviewQuality.Full, true, false, 0, out _)!.Value;
        Assert.Equal(119, forward.SourceFrame);
        Assert.Equal(73, reverse.SourceFrame);
        Assert.True(reverse.Exact);
        Assert.False(reverse.Invalidate);
        Assert.False(reverse.Simplified);
        Assert.Equal(1, reverse.OutputDivisor);
        Assert.Null(scheduler.Select(73d / 60, PreviewQuality.Full, false, false, 0, out _));
        var release = scheduler.Select(.5, PreviewQuality.Full, false, false, 0, out _)!.Value;
        Assert.Equal(30, release.SourceFrame);
        Assert.True(release.CancelSeek);
    }

    [Fact]
    public void AnUpperLimitDoesNotInventFramesOrAccumulateNtscRoundingErrors()
    {
        var slow = new FrameRate(30000, 1001);
        Assert.Same(slow, PreviewCadence.Create(slow, 30, 0, 1).Display);
        Assert.Same(slow, PreviewCadence.Create(slow, 60, 0, 1).Display);
        var fast = PreviewCadence.Create(new(60000, 1001), 24, 0, 36000);
        for (long i = 0; i < 24 * 36000; i += 293)
        {
            Assert.Equal(i * 60000 / (24 * 1001), fast.SourceFrame(i));
            Assert.Equal(i, fast.SlotAt(i / 24d));
        }
    }
}
