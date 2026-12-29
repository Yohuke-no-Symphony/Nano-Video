namespace NanoVideo.Core.Projects;

/// <summary>相对于属性宿主的本地时间，左闭右开。</summary>
public readonly record struct DriverInterval(double In, double Out)
{
    public bool Contains(double time) => In <= time && time < Out;
}
