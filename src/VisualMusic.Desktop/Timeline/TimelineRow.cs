using VisualMusic.Core.Projects;

namespace VisualMusic.Desktop.Timeline;

internal sealed record TimelineRow(Track Track, int Depth, double Top, bool Locked, Clip? Clip = null,
    EffectInstance? Effect = null, string? Property = null, string? Label = null, Transition? Transition = null)
{
    public const int GUIDE_DEPTH = 4;
    public bool CanExpand { get; init; }
    public int Branches { get; init; }
    public double[] SummaryKeys { get; init; } = [];
    public double DefaultValue { get; init; }
    public double SpanStart { get; init; }
    public double SpanEnd { get; init; }
    public bool IsTrack => Clip is null && Effect is null && Property is null && Label is null;
    public double Height => IsTrack ? Track.Kind switch
    {
        TrackKind.Group => 30,
        TrackKind.Visual => 38,
        _ => 46
    } : Property is null ? 26 : Curve is null ? 22 : 54;
    public Guid HostId => Clip?.Id ?? Track.Id;
    public double Start => (Clip?.Start ?? 0) + (Effect?.Start ?? 0);
    public double Duration(double end) => Transition?.Duration ?? Effect?.Duration ??
        Math.Max(0, (Clip?.Duration ?? end) - (Effect?.Start ?? 0));
    public AnimationCurve[] Curves => Effect?.Curves ?? Clip?.Curves ?? Track.Curves;
    public AnimationCurve? Curve => Curves.FirstOrDefault(c => c.Property == Property);
    public TimelineSelection Selection => new(Track.Id, Clip?.Id, Effect?.Id, Transition?.Id, Property: Property);
}
