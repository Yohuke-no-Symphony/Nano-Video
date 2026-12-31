using NanoVideo.Core.Projects;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

/// <summary>Input version, source start time and sampler for fixed-step playback. Supply a new version whenever input dependencies change.</summary>
public sealed record ComponentSimulation(Guid Revision, VideoTime StartSeconds,
    Func<double, (FrameContext Frame, ComponentInputs Inputs)> SampleAt);
