namespace NanoVideo.Pipeline;

/// <summary>关闭时停止接受请求。取消可由工作进程回调触发，最后一个请求退出时才释放它还在使用的资源。</summary>
internal sealed class FrameSessionLifetime(Action release) : IDisposable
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
