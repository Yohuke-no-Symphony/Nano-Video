using NanoVideo.Core.Projects;

namespace NanoVideo.Scripting;

internal static class ComponentColor
{
    internal static PropertyValue Unpack(uint color) =>
        new((color >> 16 & 255) / 255d, (color >> 8 & 255) / 255d, (color & 255) / 255d, (color >> 24) / 255d);

    internal static uint Pack(PropertyValue color)
    {
        static uint Byte(double value) => (uint)Math.Round(value * 255, MidpointRounding.AwayFromZero);
        return Byte(color.W) << 24 | Byte(color.X) << 16 | Byte(color.Y) << 8 | Byte(color.Z);
    }
}
