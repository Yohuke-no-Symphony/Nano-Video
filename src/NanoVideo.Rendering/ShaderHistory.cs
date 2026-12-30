using NanoVideo.Core.Frames;
using NanoVideo.Localization;
using SkiaSharp;

namespace NanoVideo.Rendering;

/// <summary>单个效果实例的 GPU 历史。同一程序的多个片段、预合成实例和预览会话应各自持有一份。</summary>
public sealed class ShaderHistory : IComponentState<ShaderSnapshot>, IDisposable
{
    private readonly Lock gate = new();
    private ShaderStorage storage = ShaderStorage.Create();
    private long? frame;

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

    public ShaderSnapshot Capture()
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(storage.IsClosed, this);
            return new(storage, frame, Backend);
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
            Backend = snapshot?.Backend;
            FallbackReason = null;
        }
    }

    internal SKImage? Execute(long index, bool retain, ShaderBackend backend, Func<nint, ShaderBackend, SKBitmap?> record)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(storage.IsClosed, this);
            if (retain && frame is { } last && index != last && (last == long.MaxValue || index != last + 1))
            {
                throw new InvalidOperationException(LanguageCatalog.Format("ShaderHistorySeek", last, index));
            }
            var selected = backend == ShaderBackend.Auto ? Backend ?? ShaderBackend.Gpu : backend;
            try
            {
                return Submit(selected);
            }
            // 已提交的历史只存在于原设备上。发生设备丢失时，交由时间线从源帧重放。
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
                using var target = record(batch, selected);
                if (ShaderNative.Submit(batch, target?.GetPixels() ?? 0) == 0)
                {
                    throw new InvalidOperationException($"{selected} HLSL: {ShaderNative.Error(storage)}");
                }
                frame = retain ? index : null;
                Backend = selected;
                if (target is null)
                {
                    return null;
                }
                target.SetImmutable();
                return SKImage.FromBitmap(target) ?? throw new InvalidOperationException(LanguageCatalog.Get("RenderShaderFailed"));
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
