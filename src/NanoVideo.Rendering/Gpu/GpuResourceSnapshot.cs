namespace NanoVideo.Rendering;

/// <summary>Per-session totals since tracing started. Active bytes count leases created during this trace.</summary>
public struct GpuResourceSnapshot
{
    public long BudgetBytes { get; internal set; }
    public long CachedBytes { get; internal set; }
    public long ActiveBytes { get; internal set; }
    public long PeakActiveBytes { get; internal set; }
    public long Rents { get; internal set; }
    public long Reuses { get; internal set; }
    public long Returns { get; internal set; }
    public long WindowBorrows { get; internal set; }
    public long WindowReleases { get; internal set; }
    public long AsyncSubmissions { get; internal set; }
    public long SyncSubmissions { get; internal set; }
    public int PendingSignals { get; internal set; }
    public int PeakSignals { get; internal set; }
    public double ContextWaitMs { get; internal set; }
    public double PoolWaitMs { get; internal set; }
    public double DrainMs { get; internal set; }
    public long DrainBatches { get; internal set; }
    public long DrainedPictures { get; internal set; }
    public int MaxDrainBatch { get; internal set; }
    public double ReturnMs { get; internal set; }
    public long EventCount { get; internal set; }
}
