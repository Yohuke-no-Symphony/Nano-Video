using NanoVideo.Rendering;

namespace NanoVideo.Pipeline;

internal sealed class ShaderCheckpoint : IDisposable
{
    public Dictionary<ShaderCall, ShaderSnapshot> Entries { get; } = [];
    public long ByteCount { get; private set; }

    public ShaderCheckpoint(IReadOnlyDictionary<ShaderCall, ShaderHistory> histories)
    {
        try
        {
            foreach (var (key, history) in histories)
            {
                var snapshot = history.Capture();
                Entries.Add(key, snapshot);
                ByteCount += snapshot.ByteCount;
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        foreach (var snapshot in Entries.Values)
        {
            snapshot.Dispose();
        }
        Entries.Clear();
    }
}
