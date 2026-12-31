namespace NanoVideo.Core.Projects;

public sealed record RigAnimation(Guid Id, Guid RigId, VideoTime Duration, AnimationCurve[] Curves)
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; init; }

    public const string TYPE_ID = "NanoVideo.RigAnimation";
}
