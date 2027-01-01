using System.Collections.Immutable;
using System.Text.Json.Serialization;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

/// <summary>A read-only view of the current timeline and project resources. Reads content on demand from this session.</summary>
public sealed record EditorSnapshot(long Revision, Guid TimelineId, string TimelineName, int Width, int Height, FrameRate FrameRate)
{
    public SettingsValues Settings { get; init; } = new();
    public ImmutableArray<TimelineMarker> Markers { get; init; } = [];
    public Guid? AlignmentMarkerId { get; init; }
    public ImmutableArray<TimelineVariable> Variables { get; init; } = [];
    public ImmutableArray<TimelineVariableBinding> VariableBindings { get; init; } = [];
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
        static TimelineVariable Copy(TimelineVariable variable) => variable with { Choices = [.. variable.Choices] };
        var timelines = project.Timelines.ToDictionary(line => line.Id);
        EditorClip Describe(Track track, Clip clip)
        {
            var inputs = clip.CompositionId is { } id && timelines.TryGetValue(id, out var child)
                ? child.Sequence.Blackboard.Variables.Where(v => v.IsPublic).Select(Copy).ToImmutableArray() : [];
            return new(clip.Id, track.Id, clip.Name, clip.Kind, clip.Start, clip.Duration, clip.Text?.Content)
            {
                AssetId = clip.AssetId, CompositionId = clip.CompositionId, SourceIn = clip.SourceIn, Speed = clip.Speed,
                Timing = clip.Text is { } text ? [.. text.Timing] : [], LocalOffset = clip.LocalOffset,
                Inputs = inputs,
                BlackboardInputs = inputs.Where(v => clip.BlackboardInputs.ContainsKey(v.Id))
                    .ToImmutableDictionary(v => v.Id, v => clip.BlackboardInputs[v.Id])
            };
        }
        return new(revision, project.TimelineId, project.TimelineName, project.Width, project.Height, project.FrameRate)
        {
            Settings = project.Settings,
            Markers = [.. sequence.Markers],
            AlignmentMarkerId = sequence.AlignmentMarkerId,
            Variables = [.. sequence.Blackboard.Variables.Select(Copy)],
            VariableBindings = [.. sequence.Blackboard.Bindings.Select(binding =>
                binding with { Address = binding.Address.Copy(null) })],
            Tracks = [.. sequence.Tracks.Select(track =>
                new EditorTrack(track.Id, track.Name, track.Kind, track.ParentId, track.Locked))],
            Clips = [.. sequence.Tracks.SelectMany(track => track.Clips.Select(clip => Describe(track, clip)))],
            Assets = [.. project.Assets.Select(asset => new EditorAsset(asset.Id, asset.Name, asset.Kind))],
            Controllers = [.. sequence.Controllers.Select(controller => new EditorController(controller.Id, controller.Name))]
        };
    }
}
