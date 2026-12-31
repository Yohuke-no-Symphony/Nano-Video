using NanoVideo.Core.Frames;
using NanoVideo.Localization;
using SkiaSharp;

namespace NanoVideo.Rendering;

/// <summary>GPU history for one effect instance. Each clip, precomposition instance and preview session needs its own history even when sharing a program.</summary>
public sealed class ShaderHistory : IComponentState<ShaderSnapshot>, IDisposable
{
    private readonly Lock gate = new();
    private ShaderStorage storage = ShaderStorage.Create();
    private long? frame;
    private bool nextFrameOnly;

    public long? FrameIndex
    {
        get
        {
            lock (gate)
            {
                return frame;
            }
        }
    }

    public ShaderBackend? Backend { get; private set; }
    public string? FallbackReason { get; private set; }

    public ShaderSnapshot Capture() => Capture(false);

    /// <summary>Retains the state needed to resume at the following frame. Redrawing the saved index requires a full snapshot.</summary>
    public ShaderSnapshot CaptureForNextFrame() => Capture(true);

    private ShaderSnapshot Capture(bool continuation)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(storage.IsClosed, this);
            return new(storage, frame, Backend, nextFrameOnly || continuation);
        }
    }

    public void Restore(ShaderSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        Replace(snapshot);
    }

    public void Reset() => Replace(null);

    private void Replace(ShaderSnapshot? snapshot)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(storage.IsClosed, this);
            var next = ShaderStorage.Create(snapshot?.Storage);
            storage.Dispose();
            storage = next;
            frame = snapshot?.FrameIndex;
            nextFrameOnly = snapshot?.NextFrameOnly == true;
            Backend = snapshot?.Backend;
            FallbackReason = null;
        }
    }

    internal SKImage? Execute(long index, bool retain, ShaderBackend backend, Func<nint, ShaderBackend, SKImageInfo?> record,
        ShaderTransfers? transfers = null)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(storage.IsClosed, this);
            if (retain && frame is { } last && (index == last ? nextFrameOnly : last == long.MaxValue || index != last + 1))
            {
                throw new InvalidOperationException(LanguageCatalog.Format("ShaderHistorySeek", last, index));
            }
            var selected = backend == ShaderBackend.Auto ? Backend ?? ShaderBackend.Gpu : backend;
            try
            {
                return Submit(selected);
            }
            // Committed history lives only on the original device. On device loss, let the timeline replay from source frames.
            catch (Exception ex) when (backend == ShaderBackend.Auto && selected == ShaderBackend.Gpu &&
                frame is null && ex is DllNotFoundException or EntryPointNotFoundException or InvalidOperationException)
            {
                FallbackReason = ex.Message;
                return Submit(ShaderBackend.Cpu);
            }
        }

        SKImage? Submit(ShaderBackend selected)
        {
            var batch = ShaderNative.BeginFrame(storage, !retain ? 0 : frame == index ? 2 : 1);
            if (batch == 0)
            {
                throw new OutOfMemoryException();
            }
            try
            {
                var target = record(batch, selected);
                if (ShaderNative.Submit(batch, out var image) == 0)
                {
                    image.Dispose();
                    throw new InvalidOperationException($"{selected} HLSL: {ShaderNative.Error(storage)}");
                }
                frame = retain ? index : null;
                nextFrameOnly = false;
                Backend = selected;
                if (target is not { } info)
                {
                    image.Dispose();
                    transfers?.Include(batch);
                    return null;
                }
                return image.Take(info, transfers);
            }
            finally
            {
                ShaderNative.EndFrame(batch);
                GC.KeepAlive(storage);
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            storage.Dispose();
        }
    }
}
