using NanoVideo.Core.Projects;
using NanoVideo.Scripting;

namespace NanoVideo.Desktop.Studio;

internal sealed record AssetReferenceField(Guid ObjectId, string Field, string[] AcceptedTypes, Guid? AssetId, bool CanClear)
{
    public CompositionAddress? Address { get; init; }
    public Guid? InheritedFrom { get; init; }
    public bool IsOverride { get; init; }
    public bool HasAdditionalBindings { get; init; }
    public bool Locked { get; init; }
    public bool RequiresAudio { get; init; }
    public AssetKind? TimelineSourceKind { get; init; }
    public ComponentObjectKind? ObjectKind { get; init; }
    public bool IsInherited => InheritedFrom.HasValue && !IsOverride;
    public bool AllowsTimeline => TimelineSourceKind.HasValue || AcceptedTypes.Any(type => type is "Track" or "Clip");

    public bool AcceptsTimeline(TimelineSequence sequence, Guid id) => AllowsTimeline && sequence.Tracks.Any(track =>
        track.Id == id && Accepts(track, null) || track.Clips.Any(clip => clip.Id == id && Accepts(track, clip)));

    public bool Accepts(Track track, Clip? clip)
    {
        if (ObjectKind is { } kind)
        {
            return clip is null ? ComponentObjects.Accepts(kind, track) : ComponentObjects.Accepts(kind, clip);
        }
        return TimelineSourceKind is { } input && track.Kind == TrackKind.Standard && (clip is null
            ? track.Clips.Any(item => SourceCompatibility.Accepts(input, item))
            : SourceCompatibility.Accepts(input, clip));
    }
}
