using System.Security.Cryptography;
using System.Text;

namespace NanoVideo.Core.Projects;

/// <summary>Stable identity and source ownership of an importer output.</summary>
public sealed record AssetOrigin(Guid ParentId, string Key, string Name, bool Main = false)
{
    public Guid[] Dependencies { get; init; } = [];

    public bool Equals(AssetOrigin? other) => other is not null && ParentId == other.ParentId &&
        Key == other.Key && Main == other.Main && Name == other.Name && Dependencies.SequenceEqual(other.Dependencies);

    public override int GetHashCode() => HashCode.Combine(ParentId, Key, Main, Name);

    public AssetOrigin Remap(Func<Guid, Guid> map) => this with
    {
        ParentId = map(ParentId), Dependencies = Dependencies.Select(map).ToArray()
    };

    public Guid StableId()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Key);
        var bytes = Encoding.UTF8.GetBytes($"{ParentId:N}/{Key}");
        return new Guid(SHA256.HashData(bytes).AsSpan(0, 16));
    }
}
