namespace NanoVideo.Pipeline;

internal sealed record ProxyFrame(double Start, double End, long Offset, int Length, byte[] Digest);
