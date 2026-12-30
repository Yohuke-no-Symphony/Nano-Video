namespace NanoVideo.Rendering.Effects;

/// <summary>Configures bar order, colors, duration scale and individual row positions before transitions by score track index.</summary>
public sealed record NoteTrackStyle
{
    public int Order { get; init; }
    public int? ColorIndex { get; init; }
    public double DurationScale { get; init; } = 1;
    public float Gap { get; init; }
    public float PitchScale { get; init; } = .155f;
    public float HalfHeight { get; init; } = .262f;
    public float? IntroY { get; init; }
    public float IntroLift { get; init; }
    public float IntroPitchHeight { get; init; }
    public float? IntroHalfHeight { get; init; }
    public float IntroHalfHeightDelta { get; init; }
}
