using System.Diagnostics;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

internal sealed class PreviewSample(long index, PreviewRender render)
{
    private int draws;
    private long completed;
    public long Index { get; } = index;
    public long Requested { get; } = Stopwatch.GetTimestamp();
    public long Submitted { get; private set; }
    public long DrawStarted { get; private set; }
    public long DrawFinished { get; private set; }
    internal bool WaitForGpu { get; set; } = true;
    public PreviewRender Render { get; } = render;
    public Action<GRContext?, Action<SKCanvas>>? Inspect { get; set; }
    public Action<string>? Presented { get; set; }
    public double AudioSeconds { get; private set; }
    public long Completed => Volatile.Read(ref completed);
    public int Draws => Volatile.Read(ref draws);
    internal bool PreparedTextureUsed { get; set; }
    internal double CompositeMilliseconds { get; set; }
    internal long CompositeCacheBytes { get; set; }
    internal long CompositeReady { get; set; }
    public TimeSpan ShaderTime { get; private set; }

    internal void Submit() => Submitted = Stopwatch.GetTimestamp();

    internal void BeginDraw()
    {
        if (DrawStarted == 0)
        {
            DrawStarted = Stopwatch.GetTimestamp();
        }
    }

    internal void Complete(GRContext? context, Action<SKCanvas> render, Func<double> clock)
    {
        if (Interlocked.Increment(ref draws) != 1)
        {
            return;
        }
        // Wait for the GPU only during diagnostics. Invalidations, merged submissions and redraws do not count as distinct frames.
        DrawFinished = Stopwatch.GetTimestamp();
        if (WaitForGpu)
        {
            context?.Flush(submit: true, synchronous: true);
        }
        var timestamp = Stopwatch.GetTimestamp();
        AudioSeconds = clock();
        ShaderTime = Render.Shader;
        Volatile.Write(ref completed, timestamp);
        Inspect?.Invoke(context, render);
        Presented?.Invoke(context?.Backend.ToString() ?? "CPU");
    }
}
