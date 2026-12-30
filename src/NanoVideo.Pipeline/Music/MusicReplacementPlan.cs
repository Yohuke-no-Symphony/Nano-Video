using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;
using NanoVideo.Media;
using NanoVideo.Timeline;

namespace NanoVideo.Pipeline;

/// <summary>Captures the snapshot before changing songs. Every preview starts with the same clips, inputs and controllers.</summary>
public sealed partial class MusicReplacementPlan
{
    private readonly Dictionary<Guid, Guid> isolatedIds = [];
    private readonly HashSet<Guid> trackIds;
    private readonly Dictionary<Guid, string> names = [];

    public MusicReplacementPlan(ProjectDocument document, Guid clipId)
    {
        Original = document;
        Track = document.Sequence.Tracks.SingleOrDefault(track => track.Clips.Any(clip => clip.Id == clipId))
            ?? throw new InvalidOperationException(LanguageCatalog.Get("SequenceMissingClip"));
        Target = Track.Clips.Single(clip => clip.Id == clipId);
        if (Target.Kind != ClipKind.Audio || Target.AssetId is not { } id)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidMedia"));
        }
        PreviousId = id;
        SuggestedMaster = document.MasterId == id &&
            document.Sequence.Tracks.Sum(track => track.Clips.Count(clip => clip.AssetId == id)) == 1;
        trackIds = document.Sequence.Hierarchy(Track).Select(parent => parent.Id).ToHashSet();
        Inputs = DiscoverInputs();
        Bakes = DriverBake.Enumerate(document.Sequence).Select(item => LanguageCatalog.Format("ReplaceMusicBaked",
            names.GetValueOrDefault(item.Address.ObjectId, ""), Localized("Channel", item.Address.Property),
            item.Bake.Range.In, item.Bake.Range.Out)).ToArray();
    }

    public ProjectDocument Original { get; }
    public Track Track { get; }
    public Clip Target { get; }
    public Guid PreviousId { get; }
    public bool SuggestedMaster { get; }
    public MusicReplacementInput[] Inputs { get; }
    public string[] Bakes { get; }

    public double Available(SourceSelection source) => source.Duration / Target.Speed;

    public BeatMap? ExistingBeats(Guid assetId)
    {
        // A previous track's fallback beat map cannot predict the tempo of a different file.
        var controllers = Original.Sequence.Controllers;
        var onTrack = controllers.Where(FollowsTrack).ToArray();
        return onTrack.Select(item => item.AssetBeats.GetValueOrDefault(assetId)).FirstOrDefault(map => map != null)
            ?? controllers.Where(item => item.AssetId == assetId).Select(item => item.Beats).FirstOrDefault(map => map != null)
            ?? controllers.Select(item => item.AssetBeats.GetValueOrDefault(assetId)).FirstOrDefault(map => map != null)
            ?? (assetId == PreviousId ? onTrack.Select(item => item.Beats).FirstOrDefault(map => map != null) : null);
    }

    public ProjectDocument Replace(SourceSelection source, double duration, BeatMap? beats, bool setMaster,
        IReadOnlySet<MusicReplacementInput> follow)
    {
        var asset = Original.Assets.FirstOrDefault(item => item.Id == source.AssetId);
        if (asset is null || !source.Accepts(asset, duration) || source.Streams == SourceStreams.VideoOnly ||
            asset.Kind is not (AssetKind.Audio or AssetKind.Video) || beats is { IsValid: false } ||
            follow.Any(input => input.Route != MusicInputRoute.Direct || !Inputs.Contains(input)))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("SequenceInvalidMedia"));
        }
        if (setMaster && asset.Kind != AssetKind.Audio)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("ReplaceMusicAudioMaster"));
        }
        var shortage = Target.Duration - Available(source);
        if (shortage > 1e-8)
        {
            throw new InvalidOperationException(LanguageCatalog.Format("ReplaceMusicShort", Target.Name, shortage));
        }
        var oldAsset = Original.Assets.FirstOrDefault(item => item.Id == PreviousId);
        var updated = Target with
        {
            AssetId = asset.Id,
            Name = Target.Name == oldAsset?.Name ? asset.Name : Target.Name,
            SourceIn = source.In,
            SourceDuration = duration
        };
        var sequence = TimelineProperties.ChangeClip(Original.Sequence, Target.Id, _ => updated);
        sequence = Route(sequence, asset.Id, beats, follow);
        return Validate(Original with { Sequence = sequence, MasterId = setMaster ? asset.Id : Original.MasterId });
    }

    public ProjectDocument Follow(ProjectDocument replacement, BeatFollowTargets targets, BeatMap? oldBeats,
        BeatMap? newBeats, double oldOffset, double newOffset, ICollection<BeatFollowMove> preview)
    {
        var audio = replacement.Sequence.Tracks.Single(track => track.Id == Track.Id)
            .Clips.Single(clip => clip.Id == Target.Id);
        var sequence = BeatFollow.Apply(replacement.Sequence, targets, new(Target, oldBeats, oldOffset),
            new(audio, newBeats, newOffset), Original.FrameRate, AudioMix.SAMPLE_RATE, preview);
        return Validate(replacement with { Sequence = sequence });
    }

    private bool FollowsTrack(MusicController controller) =>
        controller.TrackId is { } id && trackIds.Contains(id);

    private ProjectDocument Validate(ProjectDocument candidate)
    {
        var linked = ClipLinks.Propagate(Original, candidate);
        if (linked.Sequence != candidate.Sequence || !linked.Timelines.SequenceEqual(candidate.Timelines))
        {
            var expected = ProjectReferences.Sequences(candidate).SelectMany(item => item.Tracks).SelectMany(t => t.Clips);
            var actual = ProjectReferences.Sequences(linked).SelectMany(item => item.Tracks).SelectMany(t => t.Clips);
            var affected = expected.Zip(actual).First(pair => pair.First != pair.Second).First;
            throw new InvalidOperationException(LanguageCatalog.Format("ReplaceMusicLinked", affected.Name, affected.Start));
        }
        PropertyFrame.Validate(candidate.Sequence);
        CompositionGraph.Validate(candidate);
        return candidate;
    }
}
