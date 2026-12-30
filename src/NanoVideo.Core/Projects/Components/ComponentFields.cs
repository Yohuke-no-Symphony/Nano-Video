namespace NanoVideo.Core.Projects;

/// <summary>按稳定属性路径保存非数值覆盖和列表顺序。数字、曲线和资源沿用原有参数映射。</summary>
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
