namespace NanoVideo.Core.Projects;

/// <summary>At is measured in controller seconds. An empty From GUID matches any active state.</summary>
public sealed record RigTransition(Guid From, Guid To, VideoTime At, double Fade = 0)
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; init; }

    public Guid Id { get; init; }
    public RigCondition[] Conditions { get; init; } = [];
    public double? ExitTime { get; init; }
    public bool CanTransitionToSelf { get; init; }
    public bool NormalizedFade { get; init; }
    public VideoTime Offset { get; init; }

    public VideoTime FadeDuration(VideoTime stateDuration, double speed) =>
        NormalizedFade ? stateDuration * Fade / speed : VideoTime.FromSeconds(Fade);
    public Guid? DestinationStateId { get; init; }
    public Guid? SourceStateId { get; init; }
    public RigInterruption Interruption { get; init; }
    public bool OrderedInterruption { get; init; }
    public bool Linear { get; init; }
}
