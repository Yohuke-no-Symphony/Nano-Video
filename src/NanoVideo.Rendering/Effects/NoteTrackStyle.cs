namespace NanoVideo.Rendering.Effects;

/// <summary>按谱面轨道序号设置横条排序、配色、时值比例和切换前的独立行位置。</summary>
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
