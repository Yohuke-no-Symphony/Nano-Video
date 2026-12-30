namespace NanoVideo.Core.Frames;

/// <summary>每条实例流按时间步查找，按照最近使用顺序在各流之间回收。调用方串行化同一会话的读取和写入。</summary>
public sealed class ComponentHistory<TKey, TState> : IDisposable where TKey : notnull where TState : class
{
    private readonly Dictionary<TKey, SortedList<long, LinkedListNode<ComponentCheckpoint<TKey, TState>>>> streams = [];
    private readonly LinkedList<ComponentCheckpoint<TKey, TState>> recent = [];
    private readonly long budget;

    public ComponentHistory(long byteBudget)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(byteBudget);
        budget = byteBudget;
    }

    public long RetainedBytes { get; private set; }
    public int Count => recent.Count;

    public bool Contains(TKey key, long tick) => streams.TryGetValue(key, out var stream) && stream.ContainsKey(tick);

    /// <summary>返回不晚于指定时间的最近快照。借用的状态在下次写入或清空之前有效。</summary>
    public (long Tick, TState State)? Find(TKey key, long target)
    {
        if (!streams.TryGetValue(key, out var stream))
        {
            return null;
        }
        var low = 0;
        var high = stream.Count;
        while (low < high)
        {
            var middle = low + (high - low) / 2;
            if (stream.Keys[middle] <= target)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }
        if (low == 0)
        {
            return null;
        }
        var node = stream.Values[low - 1];
        if (node != recent.Last)
        {
            recent.Remove(node);
            recent.AddLast(node);
        }
        return (node.Value.Tick, node.Value.State);
    }

    public void Capture(TKey key, long tick, IComponentState<TState> source, long bytes)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (bytes <= budget && !Contains(key, tick))
        {
            Remember(key, tick, source.Capture(), bytes);
        }
    }

    /// <summary>接管一个已完成的快照。预算不足仅跳过缓存，所有权仍由此方法接收。</summary>
    public void Remember(TKey key, long tick, TState state, long bytes)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentOutOfRangeException.ThrowIfNegative(bytes);
        if (streams.TryGetValue(key, out var existing) && existing.TryGetValue(tick, out var stored))
        {
            if (!ReferenceEquals(stored.Value.State, state))
            {
                (state as IDisposable)?.Dispose();
            }
            return;
        }
        if (bytes > budget)
        {
            (state as IDisposable)?.Dispose();
            return;
        }
        while (RetainedBytes > budget - bytes && recent.First is { } first)
        {
            Release(first.Value);
        }
        if (!streams.TryGetValue(key, out var stream))
        {
            stream = [];
            streams.Add(key, stream);
        }
        var entry = new ComponentCheckpoint<TKey, TState>(key, tick, state, bytes);
        stream.Add(tick, recent.AddLast(entry));
        RetainedBytes += bytes;
    }

    private void Release(ComponentCheckpoint<TKey, TState> entry)
    {
        var stream = streams[entry.Key];
        recent.Remove(stream[entry.Tick]);
        stream.Remove(entry.Tick);
        if (stream.Count == 0)
        {
            streams.Remove(entry.Key);
        }
        RetainedBytes -= entry.Bytes;
        (entry.State as IDisposable)?.Dispose();
    }

    public void Clear(TKey key)
    {
        if (streams.Remove(key, out var stream))
        {
            foreach (var node in stream.Values)
            {
                recent.Remove(node);
                RetainedBytes -= node.Value.Bytes;
                (node.Value.State as IDisposable)?.Dispose();
            }
        }
    }

    public void Clear()
    {
        foreach (var item in recent)
        {
            (item.State as IDisposable)?.Dispose();
        }
        recent.Clear();
        streams.Clear();
        RetainedBytes = 0;
    }

    public void Dispose() => Clear();
}
