namespace NanoVideo.Core.Projects;

public static class RigChannels
{
    public static string Rotation(Guid id) => $"Rig.{id:N}.Rotation";
    public static string Position(Guid id) => $"Rig.{id:N}.Position";
    public static string Target(Guid id) => $"Rig.{id:N}.Target";
    public static string Weight(Guid id) => $"Rig.{id:N}.Weight";
    public static string Image(Guid id) => $"Rig.{id:N}.Image";
    public static string Opacity(Guid id) => $"Rig.{id:N}.Opacity";

    public static bool IsChannel(string? key) => key is { Length: > 37 } && key.StartsWith("Rig.", StringComparison.Ordinal) &&
        key[36] == '.' && Guid.TryParseExact(key.AsSpan(4, 32), "N", out _) &&
        key.AsSpan(37) is "Rotation" or "Position" or "Target" or "Weight" or "Image" or "Opacity";

    public static bool IsVector(string? key) => IsChannel(key) && key.AsSpan(37) is "Position" or "Target";

    public static Guid Id(string key) => Guid.ParseExact(key.AsSpan(4, 32), "N");

    public static string Map(string key, IReadOnlyDictionary<Guid, Guid> mapping) =>
        mapping.TryGetValue(Id(key), out var id) ? $"Rig.{id:N}.{key[37..]}" : key;

    public static Dictionary<string, PropertyValue> Defaults(RigAsset asset)
    {
        Dictionary<string, PropertyValue> values = [];
        foreach (var bone in asset.Bones)
        {
            values[Position(bone.Id)] = new(0, 0);
            values[Rotation(bone.Id)] = 0;
        }
        foreach (var ik in asset.Constraints)
        {
            values[Target(ik.Id)] = ik.Target;
            values[Weight(ik.Id)] = ik.Weight;
        }
        foreach (var slot in asset.Slots)
        {
            values[Image(slot.Id)] = 0;
            values[Opacity(slot.Id)] = slot.Hidden ? 0 : 1;
        }
        return values;
    }
}
