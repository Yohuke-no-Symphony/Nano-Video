namespace NanoVideo.Desktop.Variants;

internal sealed record VariantTarget(Guid Id, string Name)
{
    public override string ToString() => Name;
}
