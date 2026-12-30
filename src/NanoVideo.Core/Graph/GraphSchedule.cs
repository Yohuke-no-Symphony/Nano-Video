namespace NanoVideo.Core.Graph;

/// <summary>Traverses explicit and synthetic edges without depending on a graph language or renderer.</summary>
public static class GraphSchedule
{
    public static HashSet<Guid> Reachable(Guid sink, ILookup<Guid, Connection> incoming)
    {
        var used = new HashSet<Guid> { sink };
        var pending = new Stack<Guid>(used);
        while (pending.TryPop(out var current))
        {
            foreach (var edge in incoming[current])
            {
                if (used.Add(edge.From))
                {
                    pending.Push(edge.From);
                }
            }
        }
        return used;
    }

    public static T[] Order<T>(IReadOnlyDictionary<Guid, T> nodes, IEnumerable<Connection> connections,
        ISet<Connection> invalid, Action<Connection> cycle)
    {
        // Report only the path back to the ancestor. Its downstream consumers are not part of the cycle.
        var inputs = connections.ToLookup(edge => edge.To);
        var dependencies = nodes.Keys.ToDictionary(id => id, id => inputs[id].ToArray());
        List<T> order = [];
        HashSet<Guid> complete = [];
        Dictionary<Guid, int> visiting = [];
        List<(Guid Id, int Next)> path = [];
        foreach (var id in nodes.Keys)
        {
            if (complete.Contains(id))
            {
                continue;
            }

            path.Add((id, 0));
            visiting.Add(id, 0);
            while (path.Count > 0)
            {
                var (current, next) = path[^1];
                if (next == dependencies[current].Length)
                {
                    path.RemoveAt(path.Count - 1);
                    visiting.Remove(current);
                    complete.Add(current);
                    order.Add(nodes[current]);
                    continue;
                }

                var edge = dependencies[current][next];
                path[^1] = (current, next + 1);
                if (visiting.TryGetValue(edge.From, out var start))
                {
                    cycle(edge);
                    for (var i = start; i < path.Count; i++)
                    {
                        invalid.Add(dependencies[path[i].Id][path[i].Next - 1]);
                    }
                }
                else if (!complete.Contains(edge.From))
                {
                    visiting.Add(edge.From, path.Count);
                    path.Add((edge.From, 0));
                }
            }
        }
        return order.ToArray();
    }
}
