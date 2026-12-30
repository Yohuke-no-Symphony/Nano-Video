using System.Collections.Concurrent;
using System.Diagnostics;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Desktop.Rendering;

internal sealed class MetalPlaybackCompositor
{
    private readonly Lock gate = new();
    private readonly BlockingCollection<PlaybackFrame> pending = new(FramePipeline.PREVIEW_LEAD);
    private readonly Task worker;
    private long budget;
    private bool closed;
    private volatile bool stopped;

    internal MetalPlaybackCompositor(nint device, long limit)
    {
        Device = MetalTexture.Retain(device);
        budget = limit;
        worker = Task.Factory.StartNew(Run, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    internal nint Device { get; }

    internal void SetBudget(long bytes) => Volatile.Write(ref budget, bytes);

    internal void Submit(PlaybackFrame frame, double position)
    {
        // Once a frame is due, the window will replay it immediately. A second render competes with recovery.
        if (!frame.CanQueueAt(position))
        {
            return;
        }
        lock (gate)
        {
            if (closed)
            {
                return;
            }
            // Never wait for a free slot on the UI thread. Frames outside the queue retain their drawing commands.
            frame.Retain();
            if (!pending.TryAdd(frame))
            {
                frame.Release();
            }
        }
    }

    internal void Stop()
    {
        stopped = true;
        Close();
    }

    internal Task FinishAsync()
    {
        Close();
        return worker;
    }

    private void Close()
    {
        lock (gate)
        {
            if (!closed)
            {
                closed = true;
                pending.CompleteAdding();
            }
        }
    }

    private void Run()
    {
        var pool = MetalTexture.PushPool();
        nint queue = 0;
        try
        {
            queue = MetalTexture.CreateQueue(Device);
            if (queue == 0)
            {
                return;
            }
            using var backend = new GRMtlBackendContext { DeviceHandle = Device, QueueHandle = queue };
            // Use the same path rasterization as Avalonia.Skia to keep contour pixels identical.
            using var context = GRContext.CreateMetal(backend, new GRContextOptions { AvoidStencilBuffers = true });
            if (context is null)
            {
                return;
            }
            using var textures = new MetalTexturePool(Device);
            foreach (var frame in pending.GetConsumingEnumerable())
            {
                var inner = MetalTexture.PushPool();
                try
                {
                    if (stopped || frame.Request.Token.IsCancellationRequested)
                    {
                        return;
                    }
                    if (!frame.AwaitingDisplay)
                    {
                        continue;
                    }
                    var limit = Volatile.Read(ref budget);
                    if (context.GetResourceCacheLimit() != limit)
                    {
                        context.SetResourceCacheLimit(limit);
                    }
                    var sample = frame.Request.Sample;
                    var start = sample is null ? 0 : Stopwatch.GetTimestamp();
                    if (!frame.Precompose(context, textures))
                    {
                        return;
                    }
                    if (sample is not null)
                    {
                        sample.CompositeReady = Stopwatch.GetTimestamp();
                        sample.CompositeMilliseconds = Stopwatch.GetElapsedTime(start, sample.CompositeReady).TotalMilliseconds;
                        if (sample.Index % 60 == 0)
                        {
                            context.GetResourceCacheUsage(out _, out var bytes);
                            sample.CompositeCacheBytes = bytes;
                        }
                    }
                }
                finally
                {
                    frame.Release();
                    MetalTexture.PopPool(inner);
                }
            }
        }
        catch (Exception error)
        {
            Trace.TraceWarning("Metal preview composition failed: {0}", error);
        }
        finally
        {
            Close();
            while (pending.TryTake(out var frame))
            {
                frame.Release();
            }
            pending.Dispose();
            MetalTexture.Release(queue);
            MetalTexture.Release(Device);
            MetalTexture.PopPool(pool);
        }
    }
}
