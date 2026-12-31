namespace NanoVideo.Core.Projects;

/// <summary>Input mapping owned by the target. Controllers sample attack and decay envelopes in source time and then evaluate curves over the normalized interval.</summary>
public sealed record DriverMapping
{
    public double InputMin { get; init; }
    public double InputMax { get; init; } = 1;
    public PropertyValue OutputMin { get; init; } = new(0);
    public PropertyValue OutputMax { get; init; } = new(1);
    public Keyframe[] Curve { get; init; } = [];
    public VideoTime Attack { get; init; }
    public VideoTime Release { get; init; }
}
