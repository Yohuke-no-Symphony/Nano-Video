using System.Collections.Immutable;
using System.Text.Json;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>Replays project changes by resource ID. Unaffected compositions, assets and subsequent edits in other windows remain intact.</summary>
public sealed record ProjectChange(ProjectDocument Before, ProjectDocument After)
{
    public bool Structural { get; init; }

    public IEnumerable<Guid> ChangedTimelines()
    {
        var previous = Before.Timelines.ToDictionary(t => t.Id);
        return After.Timelines.Where(t => !Same(t, previous.GetValueOrDefault(t.Id))).Select(t => t.Id);
    }

    public ProjectDocument Restore(ProjectDocument current, bool undo)
    {
        var from = undo ? After : Before;
        var to = undo ? Before : After;
        if (Structural)
        {
            current = TimelineFiles.Capture(current);
            from = TimelineFiles.Capture(from);
            to = TimelineFiles.Capture(to);
        }
        else if (current == from || current with { Scripts = from.Scripts } == from &&
            current.Scripts.Length == from.Scripts.Length &&
            current.Scripts.Zip(from.Scripts).All(pair => Same(pair.First, pair.Second)))
        {
            return to with { TimelineFiles = current.TimelineFiles, GraphFiles = current.GraphFiles };
        }
        var timelines = Merge(current.Timelines, from.Timelines, to.Timelines, item => item.Id,
            (prior, target, active) =>
            {
                if (Structural)
                {
                    if (!Same(prior with { Name = active.Name, Path = active.Path }, active))
                    {
                        throw Conflict();
                    }
                    return target with { Name = active.Name, Path = active.Path };
                }
                if (prior.Name != active.Name || prior.Path != active.Path)
                {
                    throw Conflict();
                }
                return active with { Name = target.Name, Path = target.Path };
            });
        var active = timelines.FirstOrDefault(t => t.Id == current.TimelineId);
        if (active is null && current.Timelines.Length != 0)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("AssetInUse"));
        }
        var result = current with
        {
            TimelineName = active?.Name ?? current.TimelineName,
            Timelines = timelines,
            Folders = Merge(current.Folders, from.Folders, to.Folders, f => f.Id),
            Assets = Merge(current.Assets, from.Assets, to.Assets, a => a.Id),
            Subclips = Merge(current.Subclips, from.Subclips, to.Subclips, s => s.Id),
            Resources = Merge(current.Resources, from.Resources, to.Resources, r => r.Id),
            Graphs = Merge(current.Graphs, from.Graphs, to.Graphs, g => g.Id),
            Scripts = Merge(current.Scripts, from.Scripts, to.Scripts, s => s.Id),
            AssetFolderIds = MergeFolders(current.AssetFolderIds, from.AssetFolderIds, to.AssetFolderIds),
            ScriptFolderIds = MergeFolders(current.ScriptFolderIds, from.ScriptFolderIds, to.ScriptFolderIds),
            Name = from.Name == to.Name ? current.Name : to.Name,
            Defaults = from.Defaults == to.Defaults ? current.Defaults : to.Defaults,
            Settings = from.Settings == to.Settings ? current.Settings : to.Settings,
            ScriptNamespace = from.ScriptNamespace == to.ScriptNamespace ? current.ScriptNamespace : to.ScriptNamespace,
            Graph = from.Graph == to.Graph ? current.Graph : to.Graph
        };
        return Structural ? TimelineFiles.Activate(result, current.TimelineId) : result;
    }

    private static T[] Merge<T>(T[] current, T[] from, T[] to, Func<T, Guid> id,
        Func<T, T, T, T>? restore = null) where T : class
    {
        if (ReferenceEquals(from, to))
        {
            return current;
        }
        var old = from.ToDictionary(id);
        var next = to.ToDictionary(id);
        var changed = old.Keys.Union(next.Keys).Where(key =>
            !Same(old.GetValueOrDefault(key), next.GetValueOrDefault(key))).ToHashSet();
        if (changed.Count == 0)
        {
            return current;
        }
        var items = new List<T>(current.Length);
        foreach (var item in current)
        {
            var key = id(item);
            if (!changed.Remove(key))
            {
                items.Add(item);
                continue;
            }
            if (!old.TryGetValue(key, out var previous))
            {
                throw Conflict();
            }
            var target = next.GetValueOrDefault(key);
            if (restore is not null && target is not null)
            {
                items.Add(restore(previous, target, item));
                continue;
            }
            if (!Same(previous, item))
            {
                throw Conflict();
            }
            if (target is not null)
            {
                items.Add(target);
            }
        }
        foreach (var key in changed)
        {
            if (old.ContainsKey(key))
            {
                throw Conflict();
            }
            items.Add(next[key]);
        }
        return [.. items];
    }

    // Refresh and save may recreate equal arrays and file digests. Compare content only for assets affected by undo.
    private static bool Same<T>(T? left, T? right) where T : class
    {
        if (Equals(left, right))
        {
            return true;
        }
        if (left is ProjectResource a && right is ProjectResource b)
        {
            return a with { Revision = null } == b with { Revision = null };
        }
        if (left is ProjectAsset media && right is ProjectAsset other)
        {
            return media with { Fingerprint = null } == other with { Fingerprint = null };
        }
        if (left is ScriptAsset script && right is ScriptAsset updated)
        {
            // Compilation can populate types, menus and ports without any user edits to the source.
            return script with { MenuPath = updated.MenuPath, TypeName = updated.TypeName,
                Ports = updated.Ports, SourceHash = updated.SourceHash } == updated;
        }
        return left is not null && right is not null &&
            JsonSerializer.SerializeToUtf8Bytes(left).AsSpan().SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(right));
    }

    private static ImmutableDictionary<Guid, Guid> MergeFolders(ImmutableDictionary<Guid, Guid> current,
        ImmutableDictionary<Guid, Guid> from, ImmutableDictionary<Guid, Guid> to)
    {
        if (ReferenceEquals(from, to))
        {
            return current;
        }
        foreach (var id in from.Keys.Union(to.Keys))
        {
            if (from.GetValueOrDefault(id) == to.GetValueOrDefault(id))
            {
                continue;
            }
            if (current.GetValueOrDefault(id) != from.GetValueOrDefault(id))
            {
                throw Conflict();
            }
            current = to.TryGetValue(id, out var folder) ? current.SetItem(id, folder) : current.Remove(id);
        }
        return current;
    }

    private static InvalidOperationException Conflict() => new(LanguageCatalog.Get("HistoryConflict"));
}
