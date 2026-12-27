namespace VisualMusic.Core.Graph;

public sealed record NodePort(string Id, string Name, string Type, bool IsOutput)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? DefaultValue { get; init; }
}
