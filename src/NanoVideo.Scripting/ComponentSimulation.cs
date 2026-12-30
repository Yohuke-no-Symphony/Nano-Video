using NanoVideo.Core.Frames;
using NanoVideo.Core.Scripting;

namespace NanoVideo.Scripting;

/// <summary>固定步播放所需的输入版本、源时间起点和采样器。输入依赖改变后须使用新的版本。</summary>
public sealed record ComponentSimulation(Guid Revision, double StartSeconds,
    Func<double, (FrameContext Frame, ComponentInputs Inputs)> SampleAt);
