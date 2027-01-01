namespace NanoVideo.Desktop.Rendering;

// Owned by the UI thread. The producer can start another evaluation as soon as there is
// capacity, even when the previous frame has not yet signalled its GPU completion.
internal sealed class PlaybackSubmissions(int capacity)
{
    private readonly Queue<Task> pending = [];
    internal Task Completion { get; private set; } = Task.CompletedTask;
    internal int InFlight { get; private set; }

    internal Task Schedule(Task ready, Action<Exception?> publish)
    {
        while (pending.TryPeek(out var expired) && expired.IsCompletedSuccessfully)
        {
            pending.Dequeue();
        }
        InFlight++;
        Completion = PublishAsync(Completion, ready, publish);
        if (!Completion.IsCompletedSuccessfully)
        {
            pending.Enqueue(Completion);
        }
        return pending.Count >= capacity ? pending.Dequeue() : Task.CompletedTask;
    }

    private async Task PublishAsync(Task previous, Task ready, Action<Exception?> publish)
    {
        Exception? failure = null;
        try
        {
            // Wait for this frame's own signal even if publishing its predecessor failed.
            // Otherwise the completion callback would lose ownership of an in-flight texture.
            await (previous.IsCompletedSuccessfully ? ready : Task.WhenAll(previous, ready));
        }
        catch (Exception error)
        {
            failure = error;
        }
        InFlight--;
        publish(failure);
    }
}
