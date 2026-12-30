using System.Collections.Immutable;
using System.Text.Json.Serialization;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

/// <summary>A read-only view of the current timeline and project resources. Reads content on demand from this session.</summary>
public sealed record EditorSnapshot(long Revision, Guid TimelineId, string TimelineName, int Width, int Height, FrameRate FrameRate)
{
    public ImmutableArray<TimelineMarker> Markers { get; init; } = [];
    public ImmutableArray<EditorTrack> Tracks { get; init; } = [];
    public ImmutableArray<EditorClip> Clips { get; init; } = [];
    public ImmutableArray<EditorAsset> Assets { get; init; } = [];
    public ImmutableArray<EditorController> Controllers { get; init; } = [];

    [JsonIgnore]
    public AssetReader AssetDatabase { get; internal init; } = AssetReader.Empty;
    [JsonIgnore]
    public EditorCommands Editor { get; internal init; } = EditorCommands.Unavailable;

    public EditorChangeSetBuilder CreateChangeSet() => new(this);

    public static EditorSnapshot From(ProjectDocument project, long revision)
    {
        var sequence = project.Sequence;
        return new(revision, project.TimelineId, project.TimelineName, project.Width, project.Height, project.FrameRate)
        {
            Markers = [.. sequence.Markers],
            Tracks = [.. sequence.Tracks.Select(track =>
                new EditorTrack(track.Id, track.Name, track.Kind, track.ParentId, track.Locked))],
            Clips = [.. sequence.Tracks.SelectMany(track => track.Clips.Select(clip =>
                new EditorClip(clip.Id, track.Id, clip.Name, clip.Kind, clip.Start, clip.Duration, clip.Text?.Content)
                {
                    AssetId = clip.AssetId, CompositionId = clip.CompositionId, SourceIn = clip.SourceIn, Speed = clip.Speed
                }))],
            Assets = [.. project.Assets.Select(asset => new EditorAsset(asset.Id, asset.Name, asset.Kind))],
            Controllers = [.. sequence.Controllers.Select(controller => new EditorController(controller.Id, controller.Name))]
        };
    }
}
