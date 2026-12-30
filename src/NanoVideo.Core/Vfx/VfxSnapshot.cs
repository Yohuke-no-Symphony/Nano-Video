namespace NanoVideo.Core.Vfx;

/// <summary>仅保存完整的固定模拟步，随机数由种子和发射序号寻址。</summary>
public sealed record VfxSnapshot(long Tick, long Emitted, double RateRemainder, VfxParticle[] Particles, VfxTrail[] Trails);
