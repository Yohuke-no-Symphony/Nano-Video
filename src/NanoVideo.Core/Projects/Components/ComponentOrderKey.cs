namespace NanoVideo.Core.Projects;

/// <summary>检查器中的组件位置。内容和蒙版共享片段标识，按槽位区分。</summary>
public readonly record struct ComponentOrderKey(string Slot, Guid Id)
{
    public static ComponentOrderKey[]? Remap(ComponentOrderKey[]? order, IReadOnlyDictionary<Guid, Guid> ids) =>
        order?.Where(key => ids.ContainsKey(key.Id)).Select(key => key with { Id = ids[key.Id] }).ToArray();
}
