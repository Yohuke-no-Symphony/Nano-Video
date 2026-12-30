using System.Collections.Frozen;
using System.Diagnostics.CodeAnalysis;

namespace NanoVideo.Core;

/// <summary>Builds a read-only index from explicitly supplied modules. Each catalog owns its registrations.</summary>
public sealed class ModuleCatalog<TKey, T> where TKey : notnull
{
    private readonly FrozenDictionary<TKey, T> index;

    public ModuleCatalog(Func<T, TKey> key, params (string Name, IEnumerable<T> Entries)[] modules)
    {
        var owners = new Dictionary<TKey, string>();
        var entries = new Dictionary<TKey, T>();
        foreach (var (name, items) in modules)
        {
            foreach (var entry in items)
            {
                var id = key(entry);
                if (!owners.TryAdd(id, name))
                {
                    throw new InvalidOperationException($"Duplicate registration '{id}' in '{name}' and '{owners[id]}'.");
                }
                entries.Add(id, entry);
            }
        }
        All = Array.AsReadOnly(entries.Values.ToArray());
        index = entries.ToFrozenDictionary();
    }

    public IReadOnlyList<T> All { get; }
    public T this[TKey id] => index[id];
    public bool TryGet(TKey id, [MaybeNullWhen(false)] out T value) => index.TryGetValue(id, out value);
}
