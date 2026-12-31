using System.Collections.Immutable;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

public sealed record EditorClip(Guid Id, Guid TrackId, string Name, ClipKind Kind, VideoTime Start, VideoTime Duration, string? Text)
{
    public ImmutableArray<TextCue> Timing { get; init; } = [];
    public VideoTime LocalOffset { get; init; }
    public Guid? AssetId { get; init; }
    public Guid? CompositionId { get; init; }
    public ImmutableArray<TimelineVariable> Inputs { get; init; } = [];
    public ImmutableDictionary<Guid, BlackboardValue> BlackboardInputs { get; init; } = ImmutableDictionary<Guid, BlackboardValue>.Empty;
    public VideoTime SourceIn { get; init; }
    public double Speed { get; init; } = 1;
    public VideoTime SourceOut => SourceIn + Duration * Speed;
}
