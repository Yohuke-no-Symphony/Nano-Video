namespace NanoVideo.Core.Projects;

/// <summary>同一属性下按数组顺序执行。未指定其他属性或控制器时，输入取常数 Value。</summary>
public sealed record PropertyDriver(Guid Id, DriverOperation Operation)
{
    public bool Enabled { get; init; } = true;
    public PropertyValue Value { get; init; } = new(0);
    public PropertyReference? Source { get; init; }
    public Guid? ControllerId { get; init; }
    public string Output { get; init; } = "";
    public int? Channel { get; init; }
    public double Weight { get; init; } = 1;
    public PropertyValue Minimum { get; init; } = new(0);
    public PropertyValue Maximum { get; init; } = new(1);
    public DriverMapping? Mapping { get; init; }
    public DriverInterval[] Bypass { get; init; } = [];

    /// <summary>复制驱动并重映射组内属性。图端口按原始地址转换，未复制的对象和外部控制器保留原引用。</summary>
    public static Dictionary<string, PropertyDriver[]> Remap(IReadOnlyDictionary<string, PropertyDriver[]> drivers,
        IReadOnlyDictionary<Guid, Guid>? objectIds = null, bool preserveIds = false, Func<string, string>? propertyKey = null,
        Func<PropertyReference, PropertyReference>? mapSource = null)
    {
        PropertyDriver Copy(PropertyDriver driver)
        {
            var source = driver.Source;
            if (source is { } reference)
            {
                var mapped = mapSource?.Invoke(reference) ?? reference;
                source = objectIds is not null && objectIds.TryGetValue(mapped.ObjectId, out var id)
                    ? mapped with { ObjectId = id } : mapped;
            }
            return driver with
            {
                Id = preserveIds ? driver.Id : objectIds is not null && objectIds.TryGetValue(driver.Id, out var mappedId)
                    ? mappedId : Guid.NewGuid(),
                Source = source,
                ControllerId = driver.ControllerId is { } controller && objectIds is not null
                    ? objectIds.GetValueOrDefault(controller, controller) : driver.ControllerId,
                Mapping = driver.Mapping is { } mapping ? mapping with { Curve = [.. mapping.Curve] } : null,
                Bypass = [.. driver.Bypass]
            };
        }

        return drivers.ToDictionary(pair => propertyKey?.Invoke(pair.Key) ?? pair.Key,
            pair => pair.Value.Select(Copy).ToArray());
    }
}
