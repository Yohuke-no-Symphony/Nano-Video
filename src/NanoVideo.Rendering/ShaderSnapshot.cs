namespace NanoVideo.Rendering;

/// <summary>Retains feedback on the original device with copy-on-write. Only a full snapshot also keeps the previous frame for redrawing.</summary>
public sealed class ShaderSnapshot : IDisposable
{
    internal ShaderSnapshot(ShaderStorage storage, long? frameIndex, ShaderBackend? backend, bool nextFrameOnly)
    {
        Storage = ShaderStorage.Create(storage, nextFrameOnly);
        NextFrameOnly = nextFrameOnly;
        FrameIndex = frameIndex;
        Backend = backend;
        ByteCount = ShaderNative.HistoryBytes(Storage);
    }

    public long? FrameIndex { get; }
    public bool NextFrameOnly { get; }
    public long ByteCount { get; }
    public ShaderBackend? Backend { get; }
    internal ShaderStorage Storage { get; }

    public void Dispose() => Storage.Dispose();
}
