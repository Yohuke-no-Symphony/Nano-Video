namespace NanoVideo.Core.Graph;

public sealed record VisualNode(Guid Id, string Kind, string Label, double X, double Y)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Projects.NoteGroupScheme? GroupScheme { get; init; }
    public Guid? AssetId { get; init; }
    public Guid? MaterialId { get; init; }
    public Guid? ScriptId { get; init; }
    public Guid? GraphId { get; init; }
    public double Gain { get; init; } = 1;
    public uint Color { get; init; } = 0xFF73D8C1;
    public string Source { get; init; } = "";
    public NodePort[] Ports { get; init; } = [];
    public Guid? GroupId { get; init; }
    public string? GroupName { get; init; }
    public bool Collapsed { get; init; }
    public Dictionary<string, string> Settings { get; init; } = [];

    [System.Text.Json.Serialization.JsonIgnore]
    public Guid? BlackboardInputId => Kind == "BlackboardRead" &&
        Guid.TryParseExact(Settings.GetValueOrDefault("InputId"), "N", out var id) ? id : null;

    public VisualNode RemapBlackboardInput(IReadOnlyDictionary<Guid, Guid> ids)
    {
        if (BlackboardInputId is not { } id || !ids.TryGetValue(id, out var mapped))
        {
            return this;
        }
        return this with { Settings = new(Settings) { ["InputId"] = mapped.ToString("N") } };
    }
}
