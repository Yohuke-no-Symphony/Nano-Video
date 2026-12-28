namespace NanoVideo.Application.Tasks;

public sealed class StudioTaskHandle<T> : StudioTaskHandle
{
    internal StudioTaskHandle(StudioTaskService service, StudioTaskSnapshot snapshot, Task<T> completion)
        : base(service, snapshot, completion)
    {
    }

    public new Task<T> Completion => (Task<T>)base.Completion;

    public new Task<T> WaitAsync(CancellationToken cancellationToken = default) => Completion.WaitAsync(cancellationToken);
}
