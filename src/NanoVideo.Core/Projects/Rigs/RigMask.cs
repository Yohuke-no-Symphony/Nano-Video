namespace NanoVideo.Core.Projects;

public sealed record RigMask(Guid Id, Guid RigId)
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; init; }

    public const string TYPE_ID = "NanoVideo.RigMask";

    public double DefaultWeight { get; init; } = 1;
    public Dictionary<Guid, double> Bones { get; init; } = [];
    public Dictionary<Guid, double> Slots { get; init; } = [];
    public Dictionary<Guid, double> Constraints { get; init; } = [];
    public Dictionary<string, double> Channels { get; init; } = [];
}
