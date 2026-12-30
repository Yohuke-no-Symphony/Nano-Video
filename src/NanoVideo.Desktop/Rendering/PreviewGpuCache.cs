using System.Runtime.CompilerServices;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

internal sealed class PreviewGpuCache(long initialLimit)
{
    // 原尺寸预合成的缓存峰值约为 45 张 BGRA 画布。给下一批上传保留一个预取队列的余量。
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

    // 手动模式只受运行时报告的可用容量约束。自动模式的内存比例不参与用户输入校验。
    internal static int MaximumMiB { get; } = (int)Math.Clamp(available / MIB, 1, int.MaxValue);
    internal static int Normalize(int value) => Math.Clamp(value, 0, MaximumMiB);

    internal static void Configure(GRContext? context, SKSizeI size, int manualMiB = 0)
    {
        if (context is null)
        {
            return;
        }

        // 只在租约所属的合成线程访问上下文。镜像和不同窗口可能共用同一缓存。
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
        // 记住手动调节前的预算。恢复自动时不能用用户刚设置的数值作为自动模式下限。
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
