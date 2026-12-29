using NanoVideo.Core.Projects;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed class ComponentFrame(double seconds)
{
    private readonly Dictionary<Guid, Dictionary<string, PropertyValue>> outputs = [];
    private readonly Dictionary<Guid, IReadOnlyDictionary<string, PropertyValue>> inputs = [];
    private readonly HashSet<Guid> inactive = [];

    public double Time => seconds;
    public IReadOnlySet<Guid> Inactive => inactive;

    internal void Skip(Guid id) => inactive.Add(id);

    internal void Publish(Guid id, Dictionary<string, PropertyValue> values, IReadOnlyDictionary<string, PropertyValue> parameters)
    {
        outputs.Add(id, values);
        inputs.Add(id, parameters);
    }

    public PropertyValue? Input(Guid id, string port) =>
        inputs.TryGetValue(id, out var values) && values.TryGetValue(port, out var value) ? value : null;

    public PropertyValue? Read(Guid id, string output) =>
        outputs.TryGetValue(id, out var values) && values.TryGetValue(output, out var value) ? value : null;

    public PropertyValue? Read(DriverSignal signal) =>
        signal.Driver.ControllerId is { } id ? Read(id, signal.Driver.Output) : null;
}
