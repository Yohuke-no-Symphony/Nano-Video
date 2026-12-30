namespace NanoVideo.Scripting;

/// <summary>Sets the fixed simulation rate of a stateful component. Defaults to 60 steps per second and supports rational rates.</summary>
[AttributeUsage(AttributeTargets.Class, Inherited = true)]
public sealed class SimulationRateAttribute(int numerator, int denominator = 1) : Attribute
{
    public int Numerator { get; } = numerator;
    public int Denominator { get; } = denominator;
}
