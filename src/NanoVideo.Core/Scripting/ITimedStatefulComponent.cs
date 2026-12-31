using NanoVideo.Core.Frames;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

/// <summary>Receives fixed simulation steps as video durations while retaining the original replay protocol.</summary>
public interface ITimedStatefulComponent : IStatefulComponent
{
    void Advance(FrameContext frame, ComponentInputs inputs, VideoTime delta);

    void IStatefulComponent.Advance(FrameContext frame, ComponentInputs inputs, double deltaSeconds) =>
        Advance(frame, inputs, VideoTime.FromSeconds(deltaSeconds));
}
