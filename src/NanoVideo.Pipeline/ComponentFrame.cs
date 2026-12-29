using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed class ComponentFrame(double seconds, long frameIndex = 0)
{
    private readonly Dictionary<Guid, Dictionary<string, PropertyValue>> outputs = [];
    private readonly Dictionary<Guid, ComponentInputs> inputs = [];
    private readonly HashSet<Guid> inactive = [];

    public double Time => seconds;
    public long FrameIndex => frameIndex;
    public string? Compilation { get; private set; }
    public int? WorkerProcessId { get; private set; }
    public ScriptDiagnostic? Error { get; private set; }
    public IReadOnlySet<Guid> Inactive => inactive;

    internal void Skip(Guid id) => inactive.Add(id);

    internal void Record(ComponentInputs source, ScriptResult result)
    {
        Compilation = result.Compilation;
        WorkerProcessId = result.WorkerProcessId;
        Error = result.Diagnostics.FirstOrDefault(issue => issue.IsError);
        if (Error is null)
        {
            outputs.Add(source.InstanceId, result.ComponentOutputs);
        }
        inputs.Add(source.InstanceId, source);
    }

    public ComponentInputs? Inputs(Guid id) => inputs.GetValueOrDefault(id);

    public PropertyValue? Input(Guid id, string port) =>
        inputs.TryGetValue(id, out var values) && values.Parameters.TryGetValue(port, out var value) ? value : null;

    public PropertyValue? Read(Guid id, string output) =>
        outputs.TryGetValue(id, out var values) && values.TryGetValue(output, out var value) ? value : null;

    public PropertyValue? Read(DriverSignal signal) =>
        signal.Driver.ControllerId is { } id ? Read(id, signal.Driver.Output) : null;
}
