using NanoVideo.Core.Frames;

namespace NanoVideo.Core.Scripting;

/// <summary>A replayable component updated in fixed time steps. Evaluate only reads simulation results. Fields do not implicitly carry over to the next frame.</summary>
public interface IStatefulComponent
{
    /// <summary>Initializes state at the start of simulation for a clip or selection.</summary>
    void Initialize(FrameContext frame, ComponentInputs inputs);

    /// <summary>Advances one full time step. The frame and inputs are sampled at the end of the step.</summary>
    void Advance(FrameContext frame, ComponentInputs inputs, double deltaSeconds);

    /// <summary>Saves fully restorable state, including random generator state and event cursors. Omit process and GPU handles.</summary>
    byte[] CaptureState();

    /// <summary>Restores a snapshot into a new instance with the same compiled version, attachment and nesting path.</summary>
    void RestoreState(ReadOnlySpan<byte> state);
}
