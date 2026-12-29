using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>实例上的单属性差异。未设置表示继承，空关键帧或驱动数组表示显式移除。</summary>
public sealed record CompositionOverride(CompositionAddress Address)
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public PropertyValue? Value { get; init; }
    public string? Text { get; init; }
    public Guid? AssetId { get; init; }

    // null 继承上级，Guid.Empty 显式使用系统字体。只有非空 ID 才引用工程资源。
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public Guid? FontAssetId { get; init; }

    [JsonIgnore]
    public Guid? FontResourceId => FontAssetId == Guid.Empty ? null : FontAssetId;

    public PropertyValue? Offset { get; init; }
    public Keyframe[]? Keys { get; init; }
    public PropertyDriver[]? Drivers { get; init; }
    public PropertyDriver[] EditedDrivers { get; init; } = [];
    public Guid[] RemovedDrivers { get; init; } = [];
    public PropertyDriver[] LocalDrivers { get; init; } = [];

    [JsonIgnore]
    public bool HasValue => Value.HasValue || Text is not null || AssetId.HasValue || FontAssetId.HasValue;

    [JsonIgnore]
    public bool HasDrivers => Drivers is not null || EditedDrivers.Length > 0 || RemovedDrivers.Length > 0 || LocalDrivers.Length > 0;

    [JsonIgnore]
    public bool Empty => !HasValue && !HasDrivers && Offset is null && Keys is null;

    public CompositionOverride InheritValue() => this with { Value = null, Text = null, AssetId = null, FontAssetId = null };

    public CompositionOverride InheritDrivers() =>
        this with { Drivers = null, EditedDrivers = [], RemovedDrivers = [], LocalDrivers = [] };

    public CompositionOverride Copy(IReadOnlyDictionary<Guid, Guid>? ids = null,
        Func<PropertyReference, PropertyReference>? mapSource = null, Func<Guid, Guid>? mapAsset = null,
        bool preserveIds = false)
    {
        Guid Map(Guid id) => ids?.GetValueOrDefault(id, id) ?? id;
        PropertyDriver[] Remap(PropertyDriver[] steps, bool inherited)
        {
            if (steps.Length == 0)
            {
                return [];
            }
            var group = new Dictionary<string, PropertyDriver[]> { [Address.Target.Property] = steps };
            var copy = PropertyDriver.Remap(group, ids, preserveIds || inherited, mapSource: mapSource).Values.Single();
            return inherited ? copy.Select(d => d with { Id = Map(d.Id) }).ToArray() : copy;
        }
        return this with
        {
            Id = preserveIds ? Id : Guid.NewGuid(),
            Address = Address.Copy(ids, mapSource),
            AssetId = AssetId is { } id && mapAsset is not null ? mapAsset(id) : AssetId,
            FontAssetId = FontResourceId is { } font && mapAsset is not null ? mapAsset(font) : FontAssetId,
            Keys = Keys is null ? null : [.. Keys],
            Drivers = Drivers is null ? null : Remap(Drivers, false),
            EditedDrivers = Remap(EditedDrivers, true),
            RemovedDrivers = RemovedDrivers.Select(Map).ToArray(),
            LocalDrivers = Remap(LocalDrivers, false)
        };
    }
}
