namespace NanoVideo.Pipeline;

// 画面与检查器共享同一段预取窗口。只保留已求值的数据，读取时不运行脚本。
internal sealed class PreviewResults<T>(Func<T, double> time) where T : class
{
    private readonly T?[] frames = new T?[FramePipeline.PREVIEW_LEAD + 1];
    private readonly Lock gate = new();

    internal void Remember(T frame)
    {
        lock (gate)
        {
            // 同一时刻的重录只更新结果和顺序，不能挤掉仍在显示的另一帧。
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
