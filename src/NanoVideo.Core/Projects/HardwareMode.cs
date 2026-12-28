namespace NanoVideo.Core.Projects;

/// <summary>指定单项媒体操作使用的处理器。仅自动模式允许在初始化时回退。</summary>
public enum HardwareMode
{
    Auto,
    Cpu,
    Gpu
}
