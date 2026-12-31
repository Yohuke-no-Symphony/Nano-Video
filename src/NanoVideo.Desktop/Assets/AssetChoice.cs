namespace NanoVideo.Desktop.Assets;

internal sealed record AssetChoice(int Index, Guid? Id, string Name, string Path, string Icon,
    bool Available = true, string? Status = null, Func<int, CancellationToken, Task<byte[]>>? Preview = null)
{
    public AssetChoiceKind Kind { get; init; } = AssetChoiceKind.Reference;
    public string Type { get; init; } = "";
    public string? BuiltinId { get; init; }
    public string? Output { get; init; }
    public bool OnTimeline => Type is "Track" or "Clip";
    public Func<string, bool>? MatchesType { get; init; }
    public string Detail => string.IsNullOrEmpty(Status) ? Path : string.IsNullOrEmpty(Path) ? Status : $"{Status} · {Path}";
    public string ShortDetail { get; init; } = "";
    public bool IsCurrent { get; init; }
    public bool IsGraph { get; init; }
    public bool IsRigIcon => Preview is null && Icon is "Rig" or "RigPose" or "RigAnimation" or "RigAnimator" or "RigMask";
    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);
    public bool IsAction => Kind is AssetChoiceKind.Clear or AssetChoiceKind.Inherit;
    public string? GroupTitle { get; init; }
    public bool StartsGroup => GroupTitle is not null;

    public bool SameValue(AssetChoice other) =>
        Kind == other.Kind && Id == other.Id && BuiltinId == other.BuiltinId && Output == other.Output;
}
