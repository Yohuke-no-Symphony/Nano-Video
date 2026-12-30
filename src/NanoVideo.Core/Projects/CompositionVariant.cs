namespace NanoVideo.Core.Projects;

/// <summary>Editable variants retain the last accepted source version. Source and local objects have stable IDs.</summary>
public sealed record CompositionVariant(Guid SourceId, string BaseVersion)
{
    public Dictionary<Guid, Guid> ObjectIds { get; init; } = [];
    public VariantEdit[] Unmatched { get; init; } = [];
}
