namespace NanoVideo.Core.Projects;

public sealed record RigParameter(Guid Id, string Name, RigParameterKind Kind, double DefaultValue = 0)
{
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? ExtensionData { get; init; }

    public bool Accepts(double value) => double.IsFinite(value) && Kind switch
    {
        RigParameterKind.Float => true,
        RigParameterKind.Int => value == Math.Truncate(value) && value is >= int.MinValue and <= int.MaxValue,
        RigParameterKind.Bool or RigParameterKind.Trigger => value is 0 or 1,
        _ => false
    };
}
