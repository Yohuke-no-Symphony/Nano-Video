namespace NanoVideo.Core.Vfx;

/// <summary>供绘制的独立副本。交互预览可以跳过绘制细节，不能回写到模拟。</summary>
public sealed record VfxFrame(double Seconds, VfxSettings Settings, VfxParticle[] Particles, VfxTrail[] Trails);
