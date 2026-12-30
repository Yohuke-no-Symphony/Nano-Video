namespace NanoVideo.Pipeline;

internal sealed class FrameLease : IDisposable
{
    private readonly CancellationTokenSource? linked;
    private FrameSessionLifetime? owner;

    internal FrameLease(FrameSessionLifetime owner, CancellationToken request, CancellationToken shutdown)
    {
        this.owner = owner;
        linked = request.CanBeCanceled ? CancellationTokenSource.CreateLinkedTokenSource(request, shutdown) : null;
        Token = linked?.Token ?? shutdown;
    }

    public CancellationToken Token { get; }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref owner, null) is { } session)
        {
            linked?.Dispose();
            session.Leave();
        }
    }
}
