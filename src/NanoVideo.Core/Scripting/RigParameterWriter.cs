using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

/// <summary>Records ordered parameter changes during component evaluation. The host replays these at the timeline rate.</summary>
public sealed class RigParameterWriter
{
    private readonly ComponentInputs inputs;
    private readonly Guid target;

    internal RigParameterWriter(ComponentInputs inputs)
        : this(inputs, inputs.ObjectId, [])
    {
    }

    private RigParameterWriter(ComponentInputs inputs, Guid target, List<RigParameterWrite> writes)
    {
        this.inputs = inputs;
        this.target = target;
        Writes = writes;
    }

    internal List<RigParameterWrite> Writes { get; }

    public RigParameterWriter For(Guid clipId)
    {
        if (clipId == Guid.Empty || clipId != inputs.ObjectId && !inputs.Objects.Values.Contains(clipId))
        {
            throw new ArgumentOutOfRangeException(nameof(clipId));
        }
        return new(inputs, clipId, Writes);
    }

    public void SetFloat(Guid id, double value) => Set(id, null, RigParameterKind.Float, value);
    public void SetFloat(string name, double value) => Set(default, name, RigParameterKind.Float, value);
    public void SetInteger(Guid id, int value) => Set(id, null, RigParameterKind.Int, value);
    public void SetInteger(string name, int value) => Set(default, name, RigParameterKind.Int, value);
    public void SetBool(Guid id, bool value) => Set(id, null, RigParameterKind.Bool, value ? 1 : 0);
    public void SetBool(string name, bool value) => Set(default, name, RigParameterKind.Bool, value ? 1 : 0);
    public void SetTrigger(Guid id) => Set(id, null, RigParameterKind.Trigger, 1);
    public void SetTrigger(string name) => Set(default, name, RigParameterKind.Trigger, 1);
    public void ResetTrigger(Guid id) => Set(id, null, RigParameterKind.Trigger, 0);
    public void ResetTrigger(string name) => Set(default, name, RigParameterKind.Trigger, 0);

    private void Set(Guid id, string? name, RigParameterKind kind, double value)
    {
        if (id == Guid.Empty && string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException(nameof(id));
        }
        if (!double.IsFinite(value))
        {
            throw new ArgumentOutOfRangeException(nameof(value));
        }
        Writes.Add(new(target, id, name, kind, value));
    }
}
