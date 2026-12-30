using NanoVideo.Desktop.Rendering;
using SkiaSharp;

namespace NanoVideo.Desktop.Ui.Tests;

public sealed class PreviewGpuCacheTests
{
    private const long GIB = 1L << 30;

    [Fact]
    public void BudgetFitsTheWorkingSetAndScalesWithCanvasArea()
    {
        var initial = 29_491_200L;
        var full = PreviewGpuCache.Limit(new(3840, 2160), initial, 64 * GIB);
        var small = PreviewGpuCache.Limit(new(1920, 1080), initial, 64 * GIB);
        Assert.InRange(full, 1918L << 20, 2048L << 20);
        Assert.Equal(512L << 20, PreviewGpuCache.Limit(new(3840, 2160), initial, 16 * GIB));
        Assert.Equal(full, small * 4);
        Assert.Equal(full, PreviewGpuCache.Limit(new(1920, 1080), full, 64 * GIB));
    }

    [Fact]
    public void GrowthIsBoundedWithoutShrinkingOtherWindowsOrOverflowing()
    {
        var huge = new SKSizeI(int.MaxValue, int.MaxValue);
        Assert.Equal(GIB / 4, PreviewGpuCache.Limit(huge, 0, 8 * GIB));
        Assert.Equal(GIB, PreviewGpuCache.Limit(huge, GIB, 8 * GIB));
        Assert.Equal(GIB, PreviewGpuCache.Limit(huge, GIB, 0));
        Assert.Equal(GIB, PreviewGpuCache.Limit(new(0, 200), GIB, 64 * GIB));
        Assert.Equal(GIB, PreviewGpuCache.Limit(new(320, 240), GIB, 64 * GIB));
        PreviewGpuCache.Configure(null, huge);
    }

    [Fact]
    public void ManualBudgetAcceptsTheFullAvailableCapacityWithoutReservingIt()
    {
        var memory = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
        var maximum = (int)Math.Clamp(memory >> 20, 1L, int.MaxValue);
        Assert.Equal(maximum, PreviewGpuCache.MaximumMiB);
        var cache = new PreviewGpuCache(0);
        var budget = cache.Resolve(GRBackend.Metal, new(3840, 2160), 0, maximum);
        Assert.Equal((long)maximum << 20, budget);
        Assert.Equal(maximum, PreviewGpuCache.Normalize(int.MaxValue));
    }

    [Fact]
    public void ManualLimitsCanShrinkAndRestoringAutoIgnoresTheManualHighWaterMark()
    {
        var size = new SKSizeI(320, 240);
        var initial = 32L << 20;
        var cache = new PreviewGpuCache(initial);
        var raised = cache.Resolve(GRBackend.Metal, size, initial, 128);
        Assert.Equal(128L << 20, raised);
        Assert.Equal(initial, cache.Resolve(GRBackend.Metal, size, raised, 0));
        var small = cache.Resolve(GRBackend.Metal, size, initial, 8);
        Assert.Equal(8L << 20, small);
        Assert.Equal(initial, cache.Resolve(GRBackend.Metal, size, small, 0));
        Assert.Equal(0, PreviewGpuCache.Normalize(-10));
        Assert.Equal(PreviewGpuCache.MaximumMiB, PreviewGpuCache.Normalize(int.MaxValue));
        var other = new PreviewGpuCache(initial);
        Assert.Equal(initial, other.Resolve(GRBackend.OpenGL, new(3840, 2160), initial, 0));
    }
}
