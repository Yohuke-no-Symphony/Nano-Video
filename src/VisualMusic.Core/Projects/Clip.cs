namespace VisualMusic.Core.Projects;

public sealed record Clip(Guid Id, string Name, ClipKind Kind, double Start, double Duration)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public double End => Start + Duration;
    public Guid? AssetId { get; init; }
    public EffectInstance? Generator { get; init; }
    public EffectInstance[] Effects { get; init; } = [];
    public ClipTransform Transform { get; init; } = new();
    public double FocusX { get; init; } = .5;
    public double FocusY { get; init; } = .5;
    public AnimationCurve[] Curves { get; init; } = [];
    public double SourceIn { get; init; }
    public double? SourceDuration { get; init; }
    public double Speed { get; init; } = 1;
    public double Volume { get; init; } = 1;
    public bool Muted { get; init; }
    public double FadeIn { get; init; }
    public double FadeOut { get; init; }

    public double SourceTime(double timelineTime) => SourceIn + (timelineTime - Start) * Speed;
}
