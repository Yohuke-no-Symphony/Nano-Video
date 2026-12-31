using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;

namespace NanoVideo.Desktop.Timeline;

internal sealed record TimelineRow(Track Track, int Depth, double Top, bool Locked, Clip? Clip = null,
    EffectInstance? Effect = null, string? Property = null, string? Label = null, Transition? Transition = null)
{
    public const int GUIDE_DEPTH = 4;
    public CompositionField? Input { get; init; }
    public bool InputGroup { get; init; }
    public bool CanExpand { get; init; }
    public int Branches { get; init; }
    public VideoTime[] SummaryKeys { get; init; } = [];
    public PropertyValue? DefaultVector { get; init; }
    public NumericLayout Layout(int count) => Input?.Layout ?? (Effect is null && Clip is not null && Property == LayerChannels.LAYOUT_SIZE
        ? NumericLayout.Size : NumericLayout.For(count));
    public double DefaultValue { get; init; }
    public VideoTime SpanStart { get; init; }
    public VideoTime SpanEnd { get; init; }
    public bool IsTrack => Clip is null && Effect is null && Property is null && Label is null;
    public double TrackHeight { get; init; } = TimelineTrackView.DEFAULT_HEIGHT;
    public double Height => IsTrack ? Track.Kind == TrackKind.Group ? 30 : TrackHeight
        : Property is null ? 26 : Curve is null ? 22 : 54;
    public Guid HostId => Clip?.Id ?? Track.Id;
    public VideoTime Start => Clip is not null && Effect?.Role == EffectRole.Exit
        ? Math.Max(Clip.Start, Clip.End - (Effect.Duration ?? .5))
        : (Clip?.Start ?? 0) + (Effect?.Start ?? 0);
    public VideoTime Duration(VideoTime end) => Transition?.Duration ?? Effect?.Duration ??
        Math.Max(0, (Clip?.Duration ?? end) - (Effect?.Start ?? 0));
    public AnimationCurve[] Curves => Effect?.Curves ?? Clip?.Curves ?? Track.Curves;
    public AnimationCurve? Curve => Curves.FirstOrDefault(c => c.Property == Property);
    public TimelineSelection Selection => new(Track.Id, Clip?.Id, Effect?.Id, Transition?.Id, Property: Property);
}
