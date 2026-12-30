using System.Text.Json;
using System.Text.Json.Serialization;

namespace NanoVideo.Core.Projects;

/// <summary>Follow precomposition clip IDs from the composition root, then address the property by object ID and stable key.</summary>
public sealed record CompositionAddress(PropertyReference Target, params Guid[] InstancePath) : IJsonOnDeserialized
{
    public bool Equals(CompositionAddress? other) => other is not null && Target == other.Target &&
        InstancePath.AsSpan().SequenceEqual(other.InstancePath);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(Target);
        foreach (var id in InstancePath)
        {
            hash.Add(id);
        }
        return hash.ToHashCode();
    }

    public CompositionAddress Copy(IReadOnlyDictionary<Guid, Guid>? ids,
        Func<PropertyReference, PropertyReference>? mapSource = null)
    {
        Guid Map(Guid id) => ids?.GetValueOrDefault(id, id) ?? id;
        var target = mapSource?.Invoke(Target) ?? Target;
        return new(target with { ObjectId = Map(target.ObjectId) }, InstancePath.Select(Map).ToArray());
    }

    void IJsonOnDeserialized.OnDeserialized()
    {
        if (InstancePath is null || InstancePath.Contains(Guid.Empty) ||
            Target.ObjectId == Guid.Empty || string.IsNullOrWhiteSpace(Target.Property))
        {
            throw new JsonException(nameof(CompositionAddress));
        }
    }
}
