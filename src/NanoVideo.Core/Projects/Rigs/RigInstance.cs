namespace NanoVideo.Core.Projects;

public sealed record RigInstance(Guid RigId)
{
    public Guid? PoseId { get; init; }
    public Guid? AnimationId { get; init; }
    public bool Loop { get; init; }
    public Dictionary<string, PropertyValue> Overrides { get; init; } = [];
    public Dictionary<Guid, Guid> Mapping { get; init; } = [];
    public RigParameterBinding[] Parameters { get; init; } = [];

    public IEnumerable<Guid> References()
    {
        yield return RigId;
        if (PoseId is { } pose)
        {
            yield return pose;
        }
        if (AnimationId is { } animation)
        {
            yield return animation;
        }
    }

    public RigInstance Remap(Func<Guid, Guid> map) => this with
    {
        RigId = map(RigId),
        PoseId = PoseId is { } pose ? map(pose) : null,
        AnimationId = AnimationId is { } animation ? map(animation) : null,
        Overrides = new(Overrides), Mapping = new(Mapping),
        Parameters = Parameters.Select(p => p with
        {
            Keys = [.. p.Keys], SourceId = p.SourceId == Guid.Empty ? Guid.Empty : map(p.SourceId)
        }).ToArray()
    };

    public RigInstance With(string property, PropertyValue value) =>
        this with { Overrides = new(Overrides) { [property] = value } };
}
