using NanoVideo.Application.Tasks;

namespace NanoVideo.Desktop.Tasks;

internal sealed class StudioTaskScope(IStudioTaskService service, Func<string?> displayName,
    Func<string?>? projectPath = null)
{
    private bool closed;

    public Guid Id { get; } = Guid.NewGuid();
    public bool IsEditingRestricted => service.IsEditingRestricted(Id);

    public void Close()
    {
        closed = true;
        service.CancelScope(Id);
    }

    public Task DrainAsync() => service.DrainScopeAsync(Id);

    public Task RunAsync(string name, Func<StudioTaskContext, Task> execute, bool restrictEditing = true,
        bool canCancel = false, bool keepHistory = true, string? resource = null, CancellationToken cancellationToken = default)
    {
        return RunAsync<object?>(name, async context =>
        {
            await execute(context);
            return null;
        }, restrictEditing, canCancel, keepHistory, resource, cancellationToken);
    }

    public async Task<T> RunAsync<T>(string name, Func<StudioTaskContext, Task<T>> execute, bool restrictEditing = true,
        bool canCancel = false, bool keepHistory = true, string? resource = null, CancellationToken cancellationToken = default,
        Action<StudioTaskHandle>? submitted = null)
    {
        if (closed)
        {
            throw new OperationCanceledException();
        }
        cancellationToken.ThrowIfCancellationRequested();
        var resources = new HashSet<string>();
        if (restrictEditing)
        {
            resources.Add($"window:{Id}");
            if (projectPath?.Invoke() is { } project)
            {
                resources.Add(FileResource(project));
            }
        }
        if (resource is not null)
        {
            resources.Add(FileResource(resource));
        }
        var handle = service.Submit(new StudioTask<T>(name, execute, displayName(), canCancel, keepHistory)
        {
            ScopeId = Id, RestrictEditing = restrictEditing, Resources = resources
        });
        using var registration = cancellationToken.Register(() => handle.RequestCancel());
        submitted?.Invoke(handle);
        return await handle.Completion;
    }

    internal static string FileResource(string path)
    {
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        return OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? full.ToUpperInvariant() : full;
    }
}
