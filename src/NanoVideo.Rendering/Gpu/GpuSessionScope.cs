namespace NanoVideo.Rendering;

internal sealed class GpuSessionScope(AsyncLocal<GpuRenderSession?> slot, GpuRenderSession? previous) : IDisposable
{
    public void Dispose() => slot.Value = previous;
}
