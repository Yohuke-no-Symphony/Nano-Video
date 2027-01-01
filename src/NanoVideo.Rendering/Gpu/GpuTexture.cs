using System.Diagnostics;
using SkiaSharp;

namespace NanoVideo.Rendering;

public sealed class GpuTexture : IDisposable
{
    private readonly GpuRenderSession owner;
    private int references = 1;
    private IDisposable? sessionLease;
    private bool failed;

    internal GpuTexture(GpuRenderSession owner, nint texture, SKImageInfo info)
    {
        this.owner = owner;
        Texture = texture;
        Info = info;
    }

    public nint Texture { get; }
    public SKImageInfo Info { get; }
    public Task Ready { get; private set; } = Task.CompletedTask;
    public long ReadyAt { get; private set; }
    public bool UsesCompletionSignal { get; private set; }

    internal void Track(Task? signal)
    {
        KeepSessionAlive();
        if (signal is null)
        {
            ReadyAt = Stopwatch.GetTimestamp();
            return;
        }
        UsesCompletionSignal = true;
        Retain();
        Ready = CompleteAsync(signal);
    }

    private async Task CompleteAsync(Task signal)
    {
        try
        {
            await signal.ConfigureAwait(false);
            ReadyAt = Stopwatch.GetTimestamp();
        }
        catch
        {
            failed = true;
            throw;
        }
        finally
        {
            Dispose();
        }
    }

    // Only published frames escape their pipeline. Internal shader images may be cached by Skia
    // and must not keep their own context alive.
    public void KeepSessionAlive() => sessionLease ??= owner.Acquire();

    public SKImage Readback() => owner.Readback(this);

    public void ReleaseFrame(SKPicture picture)
    {
        if (!Ready.IsCompleted)
        {
            _ = ReleaseWhenReadyAsync(picture);
            return;
        }
        owner.Retire(picture);
        Dispose();
    }

    private async Task ReleaseWhenReadyAsync(SKPicture picture)
    {
        // Cancellation can retire the last reference to the producer's input images.
        await Ready.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        owner.Retire(picture);
        Dispose();
    }

    public GpuTexture Replay(SKPicture picture, SKSizeI logical, SKSizeI output) =>
        owner.Render(new(output.Width, output.Height, Info.ColorType, Info.AlphaType), canvas =>
        {
            canvas.Scale(output.Width / (float)logical.Width, output.Height / (float)logical.Height);
            canvas.DrawPicture(picture);
        });

    public GpuTexture Retain()
    {
        var count = Volatile.Read(ref references);
        while (count > 0)
        {
            var actual = Interlocked.CompareExchange(ref references, count + 1, count);
            if (actual == count)
            {
                return this;
            }
            count = actual;
        }
        throw new ObjectDisposedException(nameof(GpuTexture));
    }

    public SKImage? Borrow(GRContext context, nint device)
    {
        if (!Ready.IsCompletedSuccessfully)
        {
            return null;
        }
        if (OperatingSystem.IsMacOS() && context.Backend == GRBackend.Metal && device == owner.Device)
        {
            using var backend = MetalRenderDevice.Backend(Texture, Info);
            return SKImage.FromTexture(context, backend, GRSurfaceOrigin.TopLeft, Info.ColorType, Info.AlphaType,
                null, static state => ((GpuTexture)state).Dispose(), Retain());
        }
        if (OperatingSystem.IsWindows() && context.Backend == GRBackend.OpenGL)
        {
            return AngleRenderDevice.Borrow(context, this);
        }
        return null;
    }

    public void Dispose()
    {
        if (Interlocked.Decrement(ref references) == 0)
        {
            owner.Return(Texture, Info, failed);
            sessionLease?.Dispose();
        }
    }
}
