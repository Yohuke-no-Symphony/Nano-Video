namespace NanoVideo.Core.Scripting;

/// <summary>可选的组件资源准备入口。工作进程按版本与实例复用返回值，在卸载时释放。</summary>
public interface IComponentPreparation
{
    /// <summary>创建可供任意帧读取的资源，求值时通过 ComponentInputs.Resources 取得。</summary>
    IDisposable Prepare(ComponentPreparationContext context);
}
