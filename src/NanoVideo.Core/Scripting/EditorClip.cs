using System.Collections.Immutable;
using NanoVideo.Core.Projects;

namespace NanoVideo.Core.Scripting;

public sealed record EditorClip(Guid Id, Guid TrackId, string Name, ClipKind Kind, double Start, double Duration, string? Text)
{
    public Guid? AssetId { get; init; }
    public Guid? CompositionId { get; init; }
    public ImmutableArray<TimelineVariable> Inputs { get; init; } = [];
    public ImmutableDictionary<Guid, BlackboardValue> BlackboardInputs { get; init; } = ImmutableDictionary<Guid, BlackboardValue>.Empty;
    public double SourceIn { get; init; }
    public double Speed { get; init; } = 1;
    public double SourceOut => SourceIn + Duration * Speed;
}
