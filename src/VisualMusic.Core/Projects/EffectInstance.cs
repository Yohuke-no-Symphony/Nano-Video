namespace VisualMusic.Core.Projects;

public sealed record EffectInstance(Guid Id, Guid GraphId)
{
    public double Start { get; init; }
    public double? Duration { get; init; }
    public bool Enabled { get; init; } = true;
    public Dictionary<string, double> Parameters { get; init; } = [];
    public Dictionary<string, Guid> Bindings { get; init; } = [];
    public AnimationCurve[] Curves { get; init; } = [];
}
