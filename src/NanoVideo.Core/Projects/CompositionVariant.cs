namespace NanoVideo.Core.Projects;

/// <summary>可编辑的变体保留最后接受的源版本。源对象和本地对象各有稳定标识。</summary>
public sealed record CompositionVariant(Guid SourceId, string BaseVersion)
{
    public Dictionary<Guid, Guid> ObjectIds { get; init; } = [];
    public VariantEdit[] Unmatched { get; init; } = [];
}
