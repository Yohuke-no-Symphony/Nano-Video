using NanoVideo.Core.Projects;

namespace NanoVideo.Pipeline;

internal sealed partial class FramePipeline
{
    // Unmodified compositions share a pipeline. Each evaluation carries its own enclosing clip.
    private readonly AsyncLocal<Guid> instanceLogId = new();

    private ScriptLog AtInstance(ScriptLog entry)
    {
        var instance = instanceLogId.Value;
        var path = instance.ToString("N");
        return entry with { InstancePath = entry.InstancePath is null ? path : $"{path}/{entry.InstancePath}" };
    }
}
