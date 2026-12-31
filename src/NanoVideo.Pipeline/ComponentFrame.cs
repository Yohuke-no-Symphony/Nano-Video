using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

internal sealed class ComponentFrame(VideoTime seconds, long frameIndex = 0, FrameRate? rate = null)
{
    private readonly Dictionary<Guid, Dictionary<string, PropertyValue>> outputs = [];
    private readonly Dictionary<Guid, ComponentInputs> inputs = [];
    private readonly HashSet<Guid> inactive = [];
    private readonly List<RigParameterWrite> writes = [];
    private List<MaterialParameterWrite>? materialWrites;

    public IReadOnlyList<RigParameterWrite> AnimatorWrites => writes;
    public ILookup<Guid, MaterialParameterWrite>? MaterialWrites => materialWrites?.ToLookup(write => write.EffectId);

    public VideoTime Time => seconds;
    public long FrameIndex => frameIndex;
    public FrameRate? Rate => rate;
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
            if (result.MaterialWrites is { Length: > 0 } changes)
            {
                (materialWrites ??= []).AddRange(changes);
            }
            foreach (var write in result.AnimatorWrites ?? [])
            {
                if (write.TargetId != source.ObjectId && !source.Objects.Values.Contains(write.TargetId))
                {
                    throw new InvalidDataException(nameof(RigParameterWrite.TargetId));
                }
                writes.Add(write);
            }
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
