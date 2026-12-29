namespace NanoVideo.Core.Projects;

/// <summary>目标独享的输入映射。控制器按源时间取起音和衰减包络，之后在归一化区间内计算曲线。</summary>
public sealed record DriverMapping
{
    public double InputMin { get; init; }
    public double InputMax { get; init; } = 1;
    public PropertyValue OutputMin { get; init; } = new(0);
    public PropertyValue OutputMax { get; init; } = new(1);
    public Keyframe[] Curve { get; init; } = [];
    public double Attack { get; init; }
    public double Release { get; init; }
}
