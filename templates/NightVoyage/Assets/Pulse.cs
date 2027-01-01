using System;
using NanoVideo.Core.Frames;
using NanoVideo.Core.Scripting;
using NanoVideo.Scripting;

namespace NanoVideo.ProjectScripts;

[ComponentMenu("潮汐来信/星光呼吸")]
public sealed class Pulse
{
    [Input("energy", "音量")]
    public double Energy { get; set; }

    [Input("gain", "起伏幅度", .36), Range(0, 1)]
    public double Gain { get; set; }

    [Output("light", "星光亮度")]
    public double Light { get; private set; }

    public void Evaluate(FrameContext frame, ComponentInputs inputs)
    {
        var drift = .5 + .5 * Math.Sin(frame.TimeSeconds * Math.PI / 3);
        var pulse = Math.Clamp(Energy, 0, 1);
        Light = 1 - Gain * (1 - (.22 * drift + .78 * pulse));
    }
}
