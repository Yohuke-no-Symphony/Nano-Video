using NanoVideo.Core.Frames;

namespace NanoVideo.Core.Scripting;

/// <summary>按固定时间步更新的可回放组件。Evaluate 只读取模拟结果，字段不会隐式传给下一帧。</summary>
public interface IStatefulComponent
{
    /// <summary>在片段或选段的模拟起点初始化状态。</summary>
    void Initialize(FrameContext frame, ComponentInputs inputs);

    /// <summary>推进一个完整时间步。frame 和输入均采样于本步结束时刻。</summary>
    void Advance(FrameContext frame, ComponentInputs inputs, double deltaSeconds);

    /// <summary>保存可完整恢复的状态，包括随机数和事件游标。不要写入进程或 GPU 句柄。</summary>
    byte[] CaptureState();

    /// <summary>在新实例上恢复同一编译版本、同一挂载和同一嵌套路径的快照。</summary>
    void RestoreState(ReadOnlySpan<byte> state);
}
