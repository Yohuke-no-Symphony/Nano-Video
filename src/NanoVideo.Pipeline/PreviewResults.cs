namespace NanoVideo.Pipeline;

// Frames and the inspector share a prefetch window. Only evaluated data is stored and reads never run scripts.
internal sealed class PreviewResults<T>(Func<T, double> time) where T : class
{
    private readonly T?[] frames = new T?[FramePipeline.PREVIEW_LEAD + 1];
    private readonly Lock gate = new();

    internal void Remember(T frame)
    {
        lock (gate)
        {
            // Rerecording at the same time updates only the result and order. Preserve the other frame still on display.
            var index = FindIndex(time(frame));
            var move = index < 0 ? frames.Length - 1 : index;
            if (move > 0)
            {
                Array.Copy(frames, 0, frames, 1, move);
            }
            frames[0] = frame;
        }
    }

    internal T? Find(double seconds)
    {
        lock (gate)
        {
            var index = FindIndex(seconds);
            return index < 0 ? null : frames[index];
        }
    }

    private int FindIndex(double seconds)
    {
        for (var i = 0; i < frames.Length && frames[i] is { } item; i++)
        {
            if (Math.Abs(time(item) - seconds) < 1e-8)
            {
                return i;
            }
        }
        return -1;
    }

    internal void Clear()
    {
        lock (gate)
        {
            Array.Clear(frames);
        }
    }
}
