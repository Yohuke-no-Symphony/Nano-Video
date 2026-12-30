using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Vfx;

/// <summary>在粒子出生的时刻从局部内容取样，再将归一化坐标映射到发射器空间。</summary>
public readonly record struct VfxEmission(VfxMask Mask, Func<Vector2, Vector2>? Transform = null);
