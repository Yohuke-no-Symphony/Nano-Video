using System.Runtime.InteropServices;
using SkiaSharp;

namespace NanoVideo.Rendering;

internal abstract class GpuDevice : IDisposable
{
    internal nint Device { get; private protected set; }
    internal string Adapter { get; private protected set; } = "";
    internal GRContext Context { get; private protected set; } = null!;
    internal virtual nint SubmissionQueue => Device;
    private bool supportsMarkers = true;

    // Called under the producer lock, immediately after Skia submits to this queue.
    internal unsafe Task? Signal()
    {
        if (supportsMarkers)
        {
            var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var handle = GCHandle.Alloc(source);
            try
            {
                if (nv_gpu_signal(SubmissionQueue, GCHandle.ToIntPtr(handle), &Completed) != 0)
                {
                    return source.Task;
                }
            }
            catch (Exception error) when (error is EntryPointNotFoundException or DllNotFoundException)
            {
                // An older native runtime only supports synchronous publication.
            }
            handle.Free();
            supportsMarkers = false;
        }
        Context.Flush(submit: true, synchronous: true);
        return null;
    }

    [UnmanagedCallersOnly]
    private static void Completed(nint state, int error)
    {
        var handle = GCHandle.FromIntPtr(state);
        var source = (TaskCompletionSource)handle.Target!;
        handle.Free();
        if (error == 0)
        {
            source.SetResult();
        }
        else
        {
            source.SetException(new InvalidOperationException($"GPU submission failed (0x{error:x8})"));
        }
    }

    [DllImport("nanovideo_rendering")]
    private static extern unsafe int nv_gpu_signal(nint queue, nint state, delegate* unmanaged<nint, int, void> notify);

    internal abstract void Enter();
    internal abstract void Leave();
    internal abstract nint Allocate(SKImageInfo info);
    internal abstract GRBackendTexture? Bind(nint texture, SKImageInfo info, out Action? detach);
    internal virtual SKColorType Color(SKColorType type) => type;
    internal abstract void Release(nint texture);
    public abstract void Dispose();
}
