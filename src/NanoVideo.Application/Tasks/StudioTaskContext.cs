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

    /// <summary>若取消已被接受则抛出异常，否则进入不可取消的提交阶段。</summary>
    public void EnterCommit() => service.EnterCommit(handle);
}
