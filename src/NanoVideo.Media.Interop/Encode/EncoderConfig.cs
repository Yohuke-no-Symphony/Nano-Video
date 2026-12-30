using System.Runtime.InteropServices;

namespace NanoVideo.Media.Interop;

[StructLayout(LayoutKind.Sequential)]
internal readonly struct EncoderConfig(int width, int height, int fpsNumerator, int fpsDenominator,
    int codec, int mode, int container, int rateControl, int quality, int videoBitrate, int speed, bool alpha)
{
    internal readonly uint Size = (uint)Marshal.SizeOf<EncoderConfig>();
    internal readonly int Codec = codec;
    internal readonly int Mode = mode;
    internal readonly int Width = width;
    internal readonly int Height = height;
    internal readonly int Numerator = fpsNumerator;
    internal readonly int Denominator = fpsDenominator;
    internal readonly int Container = container;
    internal readonly int RateControl = rateControl;
    internal readonly int Quality = quality;
    internal readonly int VideoBitrate = videoBitrate;
    internal readonly int Speed = speed;
    internal readonly int Alpha = alpha ? 1 : 0;
}
