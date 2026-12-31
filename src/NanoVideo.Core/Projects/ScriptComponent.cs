namespace NanoVideo.Core.Projects;

/// <summary>A script can have multiple attachments. Instance IDs distinguish parameters and output bindings. Ports use keys declared by the script.</summary>
public sealed record ScriptComponent(Guid Id, Guid ScriptId) : ClipComponent
{
    public bool Enabled { get; init; } = true;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool MissingDependency { get; init; }
    public Dictionary<string, PropertyValue> Parameters { get; init; } = [];
    public Dictionary<string, Guid> Objects { get; init; } = [];
    public Dictionary<string, float[]> Series { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ComponentFields? Fields { get; init; }
    public Dictionary<string, PropertyDriver> Music { get; init; } = [];
    public AnimationCurve[] Curves { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public Dictionary<string, PropertyReference>? PublishedInputs { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public VideoTime EffectStart { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public VideoTime? EffectDuration { get; init; }

    public ScriptComponent Copy(Func<Guid, Guid> resolve, bool preserveIds = false)
    {
        return this with
        {
            Id = resolve(Id), ScriptId = resolve(ScriptId),
            Parameters = new(Parameters),
            Fields = Fields?.Copy(),
            Objects = Objects.ToDictionary(pair => pair.Key, pair => resolve(pair.Value)),
            Series = Series.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray()),
            Curves = Curves.Select(curve => curve with { Keys = [.. curve.Keys] }).ToArray(),
            Music = Music.ToDictionary(pair => pair.Key, pair => pair.Value with
            {
                Id = preserveIds ? pair.Value.Id : Guid.NewGuid(),
                ControllerId = pair.Value.ControllerId is { } source ? resolve(source) : null,
                Mapping = pair.Value.Mapping is { } map ? map with { Curve = [.. map.Curve] } : null,
                Bypass = [.. pair.Value.Bypass]
            })
        };
    }
}
