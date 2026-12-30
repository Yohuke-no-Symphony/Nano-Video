using NanoVideo.Core.Frames;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

internal sealed record SimulationStep(FrameContext Frame, ComponentInputs Inputs);
