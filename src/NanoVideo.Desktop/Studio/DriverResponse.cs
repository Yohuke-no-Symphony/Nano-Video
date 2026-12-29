using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Studio;

internal static class DriverResponse
{
    public static string[] Presets { get; } = ["DriverLinear", "DriverSmooth", "DriverEaseIn", "DriverEaseOut"];

    public static int Find(Keyframe[] keys)
    {
        for (var i = 0; i < Presets.Length; i++)
        {
            if (keys.SequenceEqual(Curve(i, [])))
            {
                return i;
            }
        }
        return Presets.Length;
    }

    public static Keyframe[] Curve(int index, Keyframe[] custom) => index switch
    {
        0 => [],
        1 => [new(0, 0) { Interpolation = InterpolationKind.Smooth }, new(1, 1)],
        2 => [new(0, 0) { Interpolation = InterpolationKind.Cubic }, new(1, 1) { InTangent = 2 }],
        3 => [new(0, 0) { Interpolation = InterpolationKind.Cubic, OutTangent = 2 }, new(1, 1)],
        _ => custom
    };
}
