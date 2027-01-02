namespace NanoVideo.Rendering;

/// <summary>Timestamp uses Stopwatch ticks at the end of the operation. Zero TraceId denotes session work.</summary>
public readonly record struct GpuResourceEvent(long Timestamp, string Kind, long TraceId, double ElapsedMs, int Count);
