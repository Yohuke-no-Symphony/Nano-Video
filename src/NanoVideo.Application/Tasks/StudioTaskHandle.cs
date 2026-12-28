namespace NanoVideo.Application.Tasks;

public class StudioTaskHandle
{
    private volatile StudioTaskService? service;
    private volatile StudioTaskSnapshot snapshot;

    internal StudioTaskHandle(StudioTaskService service, StudioTaskSnapshot snapshot, Task completion)
    {
        this.service = service;
        this.snapshot = snapshot;
        Completion = completion;
    }

    public Guid Id => snapshot.Id;
    public StudioTaskSnapshot Snapshot => snapshot;
    public Task Completion { get; }
    internal CancellationTokenSource Cancellation { get; } = new();
    internal Task CancellationCallbacks { get; set; } = Task.CompletedTask;

    public bool RequestCancel() => service?.RequestCancel(Id) ?? false;

    public Task WaitAsync(CancellationToken cancellationToken = default) => Completion.WaitAsync(cancellationToken);

    internal void Update(StudioTaskSnapshot value)
    {
        snapshot = value;
        if (value.IsFinished)
        {
            service = null;
        }
    }
}
