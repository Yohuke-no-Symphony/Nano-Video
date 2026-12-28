namespace VisualMusic.Media;

/// <summary>按显示时间排列的只读帧快照，像素为未预乘的 BGRA8888。</summary>
public sealed record VideoFrame(int Width, int Height, double Seconds, byte[] Bgra);
