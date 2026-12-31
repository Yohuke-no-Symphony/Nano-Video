namespace NanoVideo.Core.Projects;

public sealed record BlackboardValue
{
    public PropertyValue? Value { get; init; }
    public string? Text { get; init; }
    public Guid? AssetId { get; init; }

    public BlackboardValue Copy(Func<Guid, Guid> resolve) =>
        AssetId is { } id ? this with { AssetId = resolve(id) } : this;
}
