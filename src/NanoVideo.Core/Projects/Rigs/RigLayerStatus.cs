namespace NanoVideo.Core.Projects;

public sealed record RigLayerStatus(Guid LayerId, Guid[] Path, double NormalizedTime)
{
    public Guid[] FromPath { get; init; } = [];
    public Guid? TransitionId { get; init; }
    public double TransitionWeight { get; init; } = 1;
    public IReadOnlyDictionary<Guid, double> MotionWeights { get; init; } = new Dictionary<Guid, double>();
    public bool Exited { get; init; }
}
