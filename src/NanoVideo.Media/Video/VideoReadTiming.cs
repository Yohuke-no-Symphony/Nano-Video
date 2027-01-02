namespace NanoVideo.Media;

// Captured only for instrumented scrub reads. Native stages are subsets of elapsed read time.
internal sealed class VideoReadTiming(double target, bool prefetch)
{
    public double TargetSeconds { get; } = target;
    public bool Prefetch { get; } = prefetch;
    public string Path { get; set; } = "pending";
    internal long? StoredAt { get; set; }
    public double GateMs { get; set; }
    public double WorkerQueueMs { get; set; }
    public double NativeMs { get; set; }
    public double? SeekMs { get; set; }
    public double? CodecMs { get; set; }
    public double? ConversionMs { get; set; }
    public double? IndexedKeyframeSeconds { get; set; }
    public int Seeks { get; set; }
}
