namespace NanoVideo.Core.Frames;

/// <summary>Looks up each instance stream by time step and evicts across streams in least-recently-used order. Callers serialize reads and writes within a session.</summary>
public sealed class ComponentHistory<TKey, TState> : IDisposable where TKey : notnull where TState : class
{
    private readonly Dictionary<TKey, SortedList<long, LinkedListNode<ComponentCheckpoint<TKey, TState>>>> streams = [];
    private readonly LinkedList<ComponentCheckpoint<TKey, TState>> recent = [];

    public ComponentHistory(long byteBudget)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(byteBudget);
        ByteBudget = byteBudget;
    }

    public long ByteBudget { get; }
    public long RetainedBytes { get; private set; }
    public int Count => recent.Count;

    public bool Contains(TKey key, long tick) => streams.TryGetValue(key, out var stream) && stream.ContainsKey(tick);

    /// <summary>Returns the latest snapshot at or before the given time. Borrowed state remains valid until the next write or clear.</summary>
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
        if (bytes <= ByteBudget && !Contains(key, tick))
        {
            Remember(key, tick, source.Capture(), bytes);
        }
    }

    /// <summary>Takes ownership of a completed snapshot even if the cache budget is too small to store it.</summary>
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
        if (bytes > ByteBudget)
        {
            (state as IDisposable)?.Dispose();
            return;
        }
        while (RetainedBytes > ByteBudget - bytes && recent.First is { } first)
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
