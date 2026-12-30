namespace NanoVideo.Core.Frames;

/// <summary>A render session owns its mutable state. Snapshots are independent of the runtime and belong to the caller.</summary>
public interface IComponentState<TSnapshot> where TSnapshot : class
{
    TSnapshot Capture();
    void Restore(TSnapshot snapshot);
    void Reset();
}
