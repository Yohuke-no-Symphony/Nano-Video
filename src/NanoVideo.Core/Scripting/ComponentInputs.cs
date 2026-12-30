using System.Collections.Immutable;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

/// <summary>宿主在单帧开始前解析的输入快照。组件只获得本实例的参数、绑定值和对象标识。</summary>
public sealed record ComponentInputs(Guid InstanceId, Guid ObjectId)
{
    public string? InstancePath { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public ComponentFields? Fields { get; init; }
    [System.Text.Json.Serialization.JsonIgnore]
    public IDisposable? Resources { get; init; }
    public IReadOnlyDictionary<string, PropertyValue> Parameters { get; init; } =
        ImmutableDictionary<string, PropertyValue>.Empty;
    public IReadOnlyDictionary<string, double> Music { get; init; } = ImmutableDictionary<string, double>.Empty;
    public IReadOnlyDictionary<string, Guid> Objects { get; init; } = ImmutableDictionary<string, Guid>.Empty;
    public IReadOnlyDictionary<string, float[]> Series { get; init; } = ImmutableDictionary<string, float[]>.Empty;
}
