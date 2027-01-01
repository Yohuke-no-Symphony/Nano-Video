using SkiaSharp;

namespace NanoVideo.Rendering;

internal abstract class GpuDevice : IDisposable
{
    internal nint Device { get; private protected set; }
    internal string Adapter { get; private protected set; } = "";
    internal GRContext Context { get; private protected set; } = null!;

    internal abstract void Enter();
    internal abstract void Leave();
    internal abstract nint Allocate(SKImageInfo info);
    internal abstract GRBackendTexture? Bind(nint texture, SKImageInfo info, out Action? detach);
    internal virtual SKColorType Color(SKColorType type) => type;
    internal abstract void Release(nint texture);
    public abstract void Dispose();
}
