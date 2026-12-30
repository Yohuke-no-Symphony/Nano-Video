using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

public sealed record Track(Guid Id, string Name, TrackKind Kind) : IComponentHost
{
    [JsonIgnore]
    public IEnumerable<ClipComponent> MountedComponents =>
        Enumerable.Repeat<ClipComponent>(Transform, 1).Concat(Effects).Concat(Components);

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ComponentOrderKey[]? InspectorOrder { get; init; }

    public int? RenderQueue { get; init; }
    public Guid? ParentId { get; init; }
    public Clip[] Clips { get; init; } = [];
    public Transition[] Transitions { get; init; } = [];
    public EffectInstance[] Effects { get; init; } = [];
    public ScriptComponent[] Components { get; init; } = [];
    public ClipTransform Transform { get; init; } = new();
    public AnimationCurve[] Curves { get; init; } = [];
    public Dictionary<string, PropertyDriver[]> Drivers { get; init; } = [];
    public Dictionary<string, PropertyBake[]> Bakes { get; init; } = [];
    public bool Muted { get; init; }
    public bool Solo { get; init; }
    public bool Locked { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SyncLock { get; init; }
    public bool Visible { get; init; } = true;
    public double Volume { get; init; } = 1;
}
