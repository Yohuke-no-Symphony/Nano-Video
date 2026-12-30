namespace NanoVideo.Rendering;

/// <summary>Retains the current frame and the previous frame needed to recompute it. Resources remain on the original device and subsequent writes use copy-on-write.</summary>
public sealed class ShaderSnapshot : IDisposable
{
    internal ShaderSnapshot(ShaderStorage storage, long? frameIndex, ShaderBackend? backend)
    {
        Storage = ShaderStorage.Create(storage);
        FrameIndex = frameIndex;
        Backend = backend;
        ByteCount = ShaderNative.HistoryBytes(Storage);
    }

    public long? FrameIndex { get; }
    public long ByteCount { get; }
    public ShaderBackend? Backend { get; }
    internal ShaderStorage Storage { get; }

    public void Dispose() => Storage.Dispose();
}
