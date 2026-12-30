namespace NanoVideo.Application.Tasks;

public sealed class StudioTaskContext
{
    private readonly StudioTaskService service;
    private readonly StudioTaskHandle handle;

    internal StudioTaskContext(StudioTaskService service, StudioTaskHandle handle)
    {
        this.service = service;
        this.handle = handle;
        CancellationToken = handle.Cancellation.Token;
    }

    public Guid Id => handle.Id;
    public CancellationToken CancellationToken { get; }
    public void ReportProgress(StudioTaskProgress progress) => service.ReportProgress(handle, progress);

    /// <summary>Throws if cancellation was accepted. Otherwise, begins the noncancelable commit phase.</summary>
    public void EnterCommit() => service.EnterCommit(handle);
}
