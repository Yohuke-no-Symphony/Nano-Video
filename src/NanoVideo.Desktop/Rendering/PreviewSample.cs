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
    internal TimeSpan PausedAtRequest { get; } = GC.GetTotalPauseDuration();
    internal int CollectionsAtRequest { get; } = GC.CollectionCount(GC.MaxGeneration);
    internal long Started { get; set; }
    internal Guid Session { get; init; }
    internal long Generation { get; init; }
    internal long Slot { get; init; }
    internal int? PrefetchLead { get; init; }
    internal string? DiscardReason { get; private set; }
    internal long Discarded { get; private set; }
    internal long WorkerStarted { get; set; }
    internal long Prepared { get; set; }
    internal bool Background { get; init; }
    internal long RefillTarget { get; set; }
    internal long RefillWake { get; set; }
    internal long PublicationStarted { get; set; }
    internal long TextureId { get; set; }
    internal long Dispatched { get; set; }
    internal long GpuReady { get; set; }
    internal bool UsesCompletionSignal { get; set; }
    internal TimeSpan TextureImport { get; set; }
    internal TimeSpan Magnification { get; set; }
    internal TimeSpan WindowReadback { get; set; }
    internal double? SubmittedAtSeconds { get; private set; }
    internal bool ReusedScrub { get; private set; }

    internal void AdoptScrub(PreviewRender? source)
    {
        ReusedScrub = true;
        Render = source ?? Render;
    }
    public long Submitted { get; private set; }
    internal long UiRecorded { get; set; }
    public long DrawStarted { get; private set; }
    internal long LastDrawStarted { get; private set; }
    internal double? FirstSelectionSeconds { get; private set; }
    internal double? LastSelectionSeconds { get; private set; }
    public long DrawFinished { get; private set; }
    internal bool WaitForGpu { get; set; } = true;
    public PreviewRender Render { get; private set; } = render;
    public Action<GRContext?, Action<SKCanvas>>? Inspect { get; set; }
    public Action<string>? Presented { get; set; }
    public double AudioSeconds { get; private set; }
    public long Completed => Volatile.Read(ref completed);

    internal void MarkDiscarded(string reason)
    {
        if (DrawStarted == 0 && DiscardReason is null)
        {
            DiscardReason = reason;
            Discarded = Stopwatch.GetTimestamp();
        }
    }
    public int Draws => Volatile.Read(ref draws);
    internal bool PreparedTextureUsed { get; set; }
    internal string? WindowBackend { get; private set; }
    internal bool ReusedTexture { get; set; }
    internal double CompositeMilliseconds { get; set; }
    internal long CompositeCacheBytes { get; set; }
    internal long CompositeReady { get; set; }
    public TimeSpan ShaderTime { get; private set; }

    internal void Submit(double position)
    {
        SubmittedAtSeconds = position;
        Submitted = Stopwatch.GetTimestamp();
    }

    internal void BeginDraw(double? selectionSeconds = null)
    {
        // Track the last redraw to separate gaps in frame selection from late GPU completion.
        LastDrawStarted = Stopwatch.GetTimestamp();
        LastSelectionSeconds = selectionSeconds;
        if (DrawStarted == 0)
        {
            DrawStarted = LastDrawStarted;
            FirstSelectionSeconds = selectionSeconds;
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
        WindowBackend = context?.Backend.ToString() ?? "CPU";
        Volatile.Write(ref completed, timestamp);
        Inspect?.Invoke(context, render);
        Presented?.Invoke(WindowBackend);
    }
}
