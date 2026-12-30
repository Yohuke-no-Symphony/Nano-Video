namespace NanoVideo.Rendering;

/// <summary>保留当前帧及重算该帧所需的上一帧。资源常驻原设备，后续写入采用写时复制。</summary>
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
