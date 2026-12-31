using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Vfx;

namespace NanoVideo.Graph;

/// <summary>Graph instance bindings and external sampling. Event intervals exclude the start and include the end. Events at the initial position fire once.</summary>
public sealed record VfxInputs
{
    public EffectInstance? Instance { get; init; }
    public VideoTime Duration { get; init; }
    public VideoTime TimeOffset { get; init; }
    public Func<VisualNode, double, PropertyValue?>? Value { get; init; }
    public Func<VisualNode, double, double, int>? Notes { get; init; }
    public Func<VisualNode, double, double, int>? Markers { get; init; }
    public Func<VisualNode?, VfxMask?>? Mask { get; init; }
    public Func<double, VfxEmission?>? Content { get; init; }
    public Func<VisualNode, Guid?>? Texture { get; init; }
}
