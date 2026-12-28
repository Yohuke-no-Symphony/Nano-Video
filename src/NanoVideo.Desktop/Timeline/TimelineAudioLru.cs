namespace NanoVideo.Desktop.Timeline;

internal sealed class TimelineAudioLru<TKey, TValue>(long budget) where TKey : notnull where TValue : class
{
    private readonly Dictionary<TKey, (TValue Value, long Bytes, LinkedListNode<TKey> Node)> entries = [];
    private readonly LinkedList<TKey> order = new();
    private long bytes;

    public TValue? Get(TKey key)
    {
        if (!entries.TryGetValue(key, out var entry))
        {
            return null;
        }
        order.Remove(entry.Node);
        order.AddLast(entry.Node);
        return entry.Value;
    }

    public void Add(TKey key, TValue value, long size)
    {
        entries.Add(key, (value, size, order.AddLast(key)));
        bytes += size;
        while (bytes > budget && order.Count > 1)
        {
            Remove(order.First!.Value);
        }
    }

    public void Remove(TKey key)
    {
        if (entries.Remove(key, out var entry))
        {
            order.Remove(entry.Node);
            bytes -= entry.Bytes;
            (entry.Value as IDisposable)?.Dispose();
        }
    }

    public void RemoveWhere(Func<TKey, bool> matches)
    {
        foreach (var key in entries.Keys.Where(matches).ToArray())
        {
            Remove(key);
        }
    }
}
