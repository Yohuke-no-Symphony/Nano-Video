namespace NanoVideo.Core.Projects;

/// <summary>A component's inspector location. Content and masks share a clip ID and use distinct slots.</summary>
public readonly record struct ComponentOrderKey(string Slot, Guid Id)
{
    public static ComponentOrderKey[]? Remap(ComponentOrderKey[]? order, IReadOnlyDictionary<Guid, Guid> ids) =>
        order?.Where(key => ids.ContainsKey(key.Id)).Select(key => key with { Id = ids[key.Id] }).ToArray();
}
