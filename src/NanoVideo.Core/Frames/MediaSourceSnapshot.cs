using System.Collections.Immutable;
using System.Text.Json.Serialization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Frames;

/// <summary>ObjectId is the binding. Time is the analysis clock, in source time for a single stream or timeline time for a mix.</summary>
public sealed record MediaSourceSnapshot(Guid ObjectId, AssetKind Kind, VideoTime Time, ImmutableArray<MediaSourceSample> Sources)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AudioAnalysisSnapshot? Audio { get; init; }
    public ImmutableArray<NoteEvent> Notes { get; init; } = [];
}
