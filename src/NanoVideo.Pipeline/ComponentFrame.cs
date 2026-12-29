using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed class ComponentFrame(double seconds)
{
    private readonly Dictionary<Guid, Dictionary<string, PropertyValue>> outputs = [];
    private readonly HashSet<Guid> inactive = [];

    public double Time => seconds;
    public IReadOnlySet<Guid> Inactive => inactive;

    internal void Skip(Guid id) => inactive.Add(id);

    internal void Publish(Guid id, Dictionary<string, PropertyValue> values) => outputs.Add(id, values);

    public PropertyValue? Read(DriverSignal signal) =>
        signal.Driver.ControllerId is { } id && outputs.TryGetValue(id, out var values) &&
        values.TryGetValue(signal.Driver.Output, out var value) ? value : null;
}
