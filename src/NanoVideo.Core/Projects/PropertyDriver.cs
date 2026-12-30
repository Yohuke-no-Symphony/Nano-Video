namespace NanoVideo.Core.Projects;

/// <summary>Drivers on the same property run in array order. The input defaults to the constant Value when no property or controller is specified.</summary>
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

    /// <summary>Copies drivers and remaps properties within the group. Converts graph ports by original address and preserves references to uncopied objects and external controllers.</summary>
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
