namespace NanoVideo.Scripting;

/// <summary>声明有状态组件每秒的固定模拟步数，默认每秒 60 步。支持有理数帧率。</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class SimulationRateAttribute(int numerator, int denominator = 1) : Attribute
{
    public int Numerator { get; } = numerator;
    public int Denominator { get; } = denominator;
}
