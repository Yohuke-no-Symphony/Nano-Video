using NanoVideo.Core.Projects;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    // Unmodified compositions share a pipeline. Each evaluation carries its own enclosing clip.
    private readonly AsyncLocal<Guid> instanceLogId = new();
    private readonly AsyncLocal<string?> instancePath = new();

    private void EnterInstance(Guid clipId, string? parent)
    {
        instanceLogId.Value = clipId;
        instancePath.Value = parent is null ? clipId.ToString("N") : $"{parent}/{clipId:N}";
    }

    private ScriptLog AtInstance(ScriptLog entry)
    {
        var instance = instanceLogId.Value;
        var path = instance.ToString("N");
        return entry with { InstancePath = entry.InstancePath is null ? path : $"{path}/{entry.InstancePath}" };
    }
}
