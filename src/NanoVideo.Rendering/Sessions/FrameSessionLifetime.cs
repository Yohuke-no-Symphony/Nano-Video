namespace NanoVideo.Pipeline;

/// <summary>Closing stops new requests. A worker callback can trigger cancellation. Keep shared resources alive until the last request exits.</summary>
public sealed class FrameSessionLifetime(Action release) : IDisposable
{
    private readonly Lock sync = new();
    private readonly CancellationTokenSource shutdown = new();
    private int references = 1;
    private volatile bool closing;

    public bool IsClosing => closing;

    public FrameLease Enter(CancellationToken token)
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(closing, this);
            token.ThrowIfCancellationRequested();
            var lease = new FrameLease(this, token, shutdown.Token);
            references++;
            return lease;
        }
    }

    internal void Leave()
    {
        lock (sync)
        {
            if (--references != 0)
            {
                return;
            }
        }
        shutdown.Dispose();
        release();
    }

    public void Dispose()
    {
        lock (sync)
        {
            if (closing)
            {
                return;
            }
            closing = true;
        }
        try
        {
            shutdown.Cancel();
        }
        finally
        {
            Leave();
        }
    }
}
