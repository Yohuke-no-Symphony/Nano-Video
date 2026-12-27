namespace VisualMusic.Core.Frames;

/// <summary>以绘图指令中心为原点，沿宽高两个半轴从 0 到 1 插值的 ARGB 色标。</summary>
public sealed record RadialGradient(uint[] Colors, float[] Stops);
