using System.Runtime.CompilerServices;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

internal sealed class PreviewGpuCache(long initialLimit)
{
    // Full-size precomposition peaks at about 45 BGRA canvases. Reserve one prefetch queue for the next uploads.
    private const int CANVAS_COUNT = 45 + FramePipeline.PREVIEW_LEAD;
    private const int BYTES_PER_PIXEL = CANVAS_COUNT * 4;
    private const long MIB = 1024 * 1024;
    private static readonly long available = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes;
    private static readonly ConditionalWeakTable<GRContext, PreviewGpuCache> budgets = new();
    private long automatic = initialLimit;
    private long? manual;
    private MetalDevice? device;

    internal static nint GetDevice(GRContext? context) => context is not null && budgets.TryGetValue(context, out var cache)
        ? cache.device?.Device ?? 0 : 0;

    // Validate manual limits against runtime capacity alone. The automatic memory share applies only in automatic mode.
    internal static int MaximumMiB { get; } = (int)Math.Clamp(available / MIB, 1, int.MaxValue);
    internal static int Normalize(int value) => Math.Clamp(value, 0, MaximumMiB);

    internal static void Configure(GRContext? context, SKSizeI size, int manualMiB = 0)
    {
        if (context is null)
        {
            return;
        }

        // Access the context only on the composition thread that owns the lease. Mirrors and windows may share this cache.
        var budget = budgets.GetValue(context, static gpu => new(gpu.GetResourceCacheLimit()));
        if (budget.device is null && OperatingSystem.IsMacOS() && context.Backend == GRBackend.Metal)
        {
            budget.device = new();
        }
        var current = context.GetResourceCacheLimit();
        var target = budget.Resolve(context.Backend, size, current, manualMiB);
        if (target != current)
        {
            context.SetResourceCacheLimit(target);
        }
    }

    internal long Resolve(GRBackend backend, SKSizeI size, long current, int manualMiB)
    {
        // Keep the budget from before manual adjustments so restoring automatic mode does not inherit a manual minimum.
        if (current != manual)
        {
            automatic = Math.Max(automatic, current);
        }
        var value = Normalize(manualMiB);
        if (value > 0)
        {
            manual = value * MIB;
            return manual.Value;
        }
        manual = null;
        if (backend == GRBackend.Metal)
        {
            automatic = Limit(size, automatic, available);
        }
        return automatic;
    }

    internal static long Limit(SKSizeI size, long current, long memory)
    {
        var budget = memory / 32;
        if (budget <= current || size.Width <= 0 || size.Height <= 0)
        {
            return current;
        }
        var pixels = (long)size.Width * size.Height;
        return pixels > budget / BYTES_PER_PIXEL ? budget : Math.Max(current, pixels * BYTES_PER_PIXEL);
    }
}
