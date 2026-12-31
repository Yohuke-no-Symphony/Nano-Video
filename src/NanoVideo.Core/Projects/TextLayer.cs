namespace NanoVideo.Core.Projects;

public sealed record TextLayer(string Content) : TextStyle
{
    public Guid? StyleId { get; init; }
    public string[] Overrides { get; init; } = [];
    public TextStyleOverride[] Runs { get; init; } = [];
    public TextCue[] Timing { get; init; } = [];
    public AnimationCurve[][] CueMotions { get; init; } = [];
    public double Reveal { get; init; } = 1;
    public double Rise { get; init; }
}
