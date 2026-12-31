using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Studio;

internal sealed record DriverSource(string Label, int Channels, PropertyReference? Address = null,
    Guid? ControllerId = null, string Output = "", bool IsMusic = false)
{
    public double? ScalarDefault { get; init; }
    public bool Constant => Address is null && ControllerId is null;

    public bool Matches(PropertyDriver driver) =>
        driver.Source == Address && driver.ControllerId == ControllerId && driver.Output == Output;

    public override string ToString() => Label;
}
