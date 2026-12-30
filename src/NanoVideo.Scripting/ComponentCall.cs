using NanoVideo.Core.Frames;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

/// <summary>Component calls for one source frame. Each item retains its local clip clock, object ID and instance ID.</summary>
public readonly record struct ComponentCall(Guid ScriptId, FrameContext Frame, ComponentInputs Inputs)
{
    internal bool CanShareRequest(ComponentCall first, ScriptBuild build) =>
        build.Files.GetValueOrDefault(ScriptId)?.Analysis?.Component is { SimulationRate: null, RequiredTypes.Length: 0 } &&
        Frame.FrameIndex == first.Frame.FrameIndex && Frame.FrameRate == first.Frame.FrameRate &&
        Frame.SourceSeconds == first.Frame.SourceSeconds && Inputs.InstancePath == first.Inputs.InstancePath &&
        Inputs is { Fields: null, Series.Count: 0, Objects.Count: 0, Music.Count: 0 };
}
