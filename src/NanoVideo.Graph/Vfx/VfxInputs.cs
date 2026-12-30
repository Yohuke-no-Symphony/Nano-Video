using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Vfx;

namespace NanoVideo.Graph;

/// <summary>图的实例绑定和外部采样。事件区间左开右闭，起点的事件只触发一次。</summary>
public sealed record VfxInputs
{
    public EffectInstance? Instance { get; init; }
    public double Duration { get; init; }
    public double TimeOffset { get; init; }
    public Func<VisualNode, double, PropertyValue?>? Value { get; init; }
    public Func<VisualNode, double, double, int>? Notes { get; init; }
    public Func<VisualNode, double, double, int>? Markers { get; init; }
    public Func<VisualNode?, VfxMask?>? Mask { get; init; }
    public Func<double, VfxEmission?>? Content { get; init; }
    public Func<VisualNode, Guid?>? Texture { get; init; }
}
