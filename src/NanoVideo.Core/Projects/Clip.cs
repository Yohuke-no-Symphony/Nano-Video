namespace NanoVideo.Core.Projects;

public sealed record Clip(Guid Id, string Name, ClipKind Kind, double Start, double Duration)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public double End => Start + Duration;
    public int? RenderQueue { get; init; }
    public Guid? QueueSourceId { get; init; }
    public Guid? AssetId { get; init; }
    public TextLayer? Text { get; init; }
    public ShapeLayer? Shape { get; init; }
    public LayerBox? Box { get; init; }
    public LayerMask? Mask { get; init; }
    public Guid? CompositionId { get; init; }
    public CompositionOverride[] PropertyOverrides { get; init; } = [];
    public Dictionary<Guid, string> TextOverrides { get; init; } = [];
    public Dictionary<Guid, Guid> ImageOverrides { get; init; } = [];
    public string? FieldName { get; init; }
    public Guid? StyleLink { get; init; }
    public Guid? AnimationLink { get; init; }
    public Guid? EffectsLink { get; init; }
    public double LocalOffset { get; init; }
    public double? LocalDuration { get; init; }
    public bool IncludeAudio { get; init; } = true;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasSound => Kind == ClipKind.Audio || (Kind is ClipKind.Video or ClipKind.Composition && IncludeAudio);
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasPicture => Kind is ClipKind.Video or ClipKind.Image or ClipKind.Effect or ClipKind.Text
        or ClipKind.Shape or ClipKind.Composition or ClipKind.Adjustment;
    public EffectInstance? Generator { get; init; }
    public EffectInstance[] Effects { get; init; } = [];
    public ScriptComponent[] Components { get; init; } = [];
    public ClipTransform Transform { get; init; } = new();
    public Vector2 Focus { get; init; } = new(.5, .5);
    [System.Text.Json.Serialization.JsonIgnore]
    public double FocusX { get => Focus.X; init => Focus = Focus with { X = value }; }
    [System.Text.Json.Serialization.JsonIgnore]
    public double FocusY { get => Focus.Y; init => Focus = Focus with { Y = value }; }
    public AnimationCurve[] Curves { get; init; } = [];
    public Dictionary<string, PropertyDriver[]> Drivers { get; init; } = [];
    public Dictionary<string, PropertyBake[]> Bakes { get; init; } = [];
    public double SourceIn { get; init; }
    public double? SourceDuration { get; init; }
    public double Speed { get; init; } = 1;
    public double Volume { get; init; } = 1;
    public bool Muted { get; init; }
    public double FadeIn { get; init; }
    public double FadeOut { get; init; }

    public double SourceTime(double timelineTime) => SourceIn + (timelineTime - Start) * Speed;
}
