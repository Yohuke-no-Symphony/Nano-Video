using System.Runtime.InteropServices;

namespace NanoVideo.Media.Interop;

[StructLayout(LayoutKind.Sequential)]
internal readonly struct EncoderConfig(int width, int height, int fpsNumerator, int fpsDenominator, bool hevc, int mode)
{
    internal readonly uint Size = (uint)Marshal.SizeOf<EncoderConfig>();
    internal readonly int Codec = hevc ? 1 : 0;
    internal readonly int Mode = mode;
    internal readonly int Width = width;
    internal readonly int Height = height;
    internal readonly int Numerator = fpsNumerator;
    internal readonly int Denominator = fpsDenominator;
}
