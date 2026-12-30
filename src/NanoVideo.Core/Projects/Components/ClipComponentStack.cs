namespace NanoVideo.Core.Projects;

/// <summary>Immutable component slots for required, mutually exclusive and repeatable components. Legacy project fields share the same data.</summary>
public sealed record ClipComponentStack
{
    public ClipTransform Transform { get; init; } = new();
    public ContentComponent? Content { get; init; }
    public LayerMask? Mask { get; init; }
    public EffectInstance[] Effects { get; init; } = [];
    public ScriptComponent[] Scripts { get; init; } = [];

    public IEnumerable<ClipComponent> Items
    {
        get
        {
            yield return Transform;
            if (Content is { } source)
            {
                yield return source;
            }
            if (Mask is { } mask)
            {
                yield return mask;
            }
            foreach (var item in Effects)
            {
                yield return item;
            }
            foreach (var script in Scripts)
            {
                yield return script;
            }
        }
    }

    internal ClipComponentStack WithKind(ClipKind kind)
    {
        if (kind == (Content?.Kind ?? ClipKind.Empty))
        {
            return this;
        }
        var next = ContentComponent.Create(kind);
        if (next is AudioContent or MovieContent && Content is MovieContent or AudioContent)
        {
            next = next with { AssetId = Content.AssetId };
        }
        return this with { Content = next };
    }
}
