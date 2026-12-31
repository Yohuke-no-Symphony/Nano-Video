using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

internal sealed record SimulationKey(string Version, Guid ScriptId, Guid InstanceId, Guid OwnerId,
    string? InstancePath, string InputVersion, FrameRate Rate, VideoTime StartSeconds)
{
    public bool Matches(ComponentInputs inputs) =>
        inputs.InstanceId == InstanceId && inputs.ObjectId == OwnerId && inputs.InstancePath == InstancePath;
}
