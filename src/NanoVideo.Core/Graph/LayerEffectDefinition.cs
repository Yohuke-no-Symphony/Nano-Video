using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Graph;

/// <summary>A reusable processing step. OwnerId identifies the target layer at application time. The definition retains neither the test layer nor the original media.</summary>
public sealed record LayerEffectDefinition(Guid OwnerId)
{
    public ScriptComponent[] Components { get; init; } = [];
    public Dictionary<string, PropertyDriver[]> Drivers { get; init; } = [];
    public AnimationCurve[] Curves { get; init; } = [];
    public EffectInstance[] Effects { get; init; } = [];
    public LayerEffectPort[] Ports { get; init; } = [];
}
