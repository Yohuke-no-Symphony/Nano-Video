namespace NanoVideo.Core.Frames;

/// <summary>渲染会话独占可变状态，快照与运行时相互独立。调用方拥有捕获的快照。</summary>
public interface IComponentState<TSnapshot> where TSnapshot : class
{
    TSnapshot Capture();
    void Restore(TSnapshot snapshot);
    void Reset();
}
