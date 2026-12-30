using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

// Readers may release several frames together. Retain one idle batch without waiting on active readers.
internal sealed class MetalTexturePool(nint device) : IDisposable
{
    private readonly Lock gate = new();
    private readonly Stack<MetalTexture> idle = new(FramePipeline.PREVIEW_BATCH);
    private SKSizeI canvas;
    private bool closed;

    internal nint Device { get; } = device;

    internal MetalTexture Rent(SKSizeI size, out bool reused)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(closed, this);
            if (size != canvas)
            {
                ClearIdle();
                canvas = size;
            }
            if (idle.TryPop(out var texture))
            {
                reused = true;
                texture.RetainReference();
                return texture;
            }
        }
        reused = false;
        return new(this, size);
    }

    internal void Return(MetalTexture texture)
    {
        lock (gate)
        {
            if (!closed && texture.Size == canvas && idle.Count < FramePipeline.PREVIEW_BATCH && !texture.IsInvalid)
            {
                idle.Push(texture);
                return;
            }
        }
        texture.Dispose();
    }

    public void Dispose()
    {
        lock (gate)
        {
            closed = true;
            ClearIdle();
        }
    }

    private void ClearIdle()
    {
        while (idle.TryPop(out var texture))
        {
            texture.Dispose();
        }
    }
}
