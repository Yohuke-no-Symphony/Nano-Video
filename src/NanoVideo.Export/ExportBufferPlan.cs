namespace NanoVideo.Export;

internal readonly record struct ExportBufferPlan(int Parallelism, int PaddingBytes = 0, bool Overlap = false,
    int RasterParallelism = 1)
{
    // nv_encoder::Push needs 16 readable bytes beyond the plane to call libswscale directly.
    private const int PADDING = 16;

    internal int InFlight => Math.Max(Parallelism, RasterParallelism);
    internal int BufferCount => InFlight + (Overlap ? 1 : 0);

    internal static ExportBufferPlan ForWorker(int frameBytes, bool concurrent, long budget, int processors,
        bool allowOverlap = true, bool allowPadding = true, bool allowRecording = false)
    {
        var padding = allowPadding && frameBytes <= Array.MaxLength - PADDING ? PADDING : 0;
        var capacity = budget / checked(frameBytes + padding);
        if (concurrent)
        {
            return new((int)Math.Clamp(capacity, 1, Math.Clamp(processors / 2, 1, 6)), padding);
        }
        if (allowRecording && allowOverlap)
        {
            // Allow two retained input images per recording alongside its output, plus one encoder buffer.
            var slots = Math.Min((capacity - 1) / 3, Math.Min(processors / 2, 4));
            if (slots >= 2)
            {
                return new(1, padding, true, (int)slots);
            }
        }
        // Never run two simulation steps concurrently.
        return new(1, padding, allowOverlap && capacity >= 2);
    }

    internal byte[][] Allocate(int frameBytes)
    {
        var buffers = new byte[BufferCount][];
        for (var i = 0; i < buffers.Length; i++)
        {
            var buffer = GC.AllocateUninitializedArray<byte>(checked(frameBytes + PaddingBytes), pinned: true);
            buffer.AsSpan(frameBytes).Clear();
            buffers[i] = buffer;
        }
        return buffers;
    }
}
