namespace NanoVideo.Core.Projects;

/// <summary>A half-open time interval local to the property host.</summary>
public readonly record struct DriverInterval(double In, double Out)
{
    public bool Contains(double time) => In <= time && time < Out;
}
