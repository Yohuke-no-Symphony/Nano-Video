namespace NanoVideo.Core.Projects;

public sealed record TimelineBlackboard
{
    private const string PREFIX = "Blackboard.";
    public TimelineVariable[] Variables { get; init; } = [];
    public TimelineVariableBinding[] Bindings { get; init; } = [];

    public static string Key(Guid id) => PREFIX + id.ToString("N");

    public static bool TryGetId(string key, out Guid id)
    {
        id = default;
        return key.StartsWith(PREFIX, StringComparison.Ordinal) && Guid.TryParseExact(key.AsSpan(PREFIX.Length), "N", out id);
    }

    public static string RemapKey(string key, IReadOnlyDictionary<Guid, Guid> ids) =>
        TryGetId(key, out var id) && ids.TryGetValue(id, out var mapped) ? Key(mapped) : key;

    public TimelineBlackboard WithoutOwners(IReadOnlySet<Guid> removed)
    {
        if (Bindings.Length == 0)
        {
            return this;
        }
        var retained = Bindings.Where(binding => !removed.Contains(
            binding.Address.InstancePath.FirstOrDefault(binding.Address.Target.ObjectId))).ToArray();
        return retained.Length == Bindings.Length ? this : this with { Bindings = retained };
    }

    public TimelineVariable? Bound(PropertyReference target)
    {
        var binding = Array.Find(Bindings, b => b.Address.InstancePath.Length == 0 && b.Address.Target == target);
        return binding is null ? null : Array.Find(Variables, v => v.Id == binding.VariableId);
    }
}
