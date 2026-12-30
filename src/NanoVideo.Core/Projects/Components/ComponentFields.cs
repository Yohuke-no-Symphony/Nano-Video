namespace NanoVideo.Core.Projects;

/// <summary>Stores nonnumeric overrides and list order by stable property path. Numbers, curves and resources retain their existing parameter mappings.</summary>
public sealed record ComponentFields
{
    public Dictionary<string, ComponentLiteral> Values { get; init; } = [];
    public Dictionary<string, Guid[]> Lists { get; init; } = [];

    public ComponentFields Copy() => new()
    {
        Values = new(Values),
        Lists = Lists.ToDictionary(pair => pair.Key, pair => pair.Value.ToArray())
    };
}
