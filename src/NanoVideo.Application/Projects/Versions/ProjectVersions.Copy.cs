using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectVersions
{
    // 目标为新工程的暂存目录。只携带仍被合成和输出引用的版本，排队副本、临时检查和锁都属于原工程。
    internal void CopyRetained(ProjectFile target, bool includeOutputs)
    {
        if (!Directory.Exists(root))
        {
            return;
        }
        using var access = Access(write: false);
        var source = ReadReferences();
        var references = new Dictionary<string, string>();
        foreach (var timeline in target.Document.Timelines)
        {
            if (includeOutputs)
            {
                Include(OutputReference(timeline.Id));
            }
            if (timeline.Variant is { } lineage)
            {
                references[CompositionVariants.BaseReference(timeline.Id)] = lineage.BaseVersion;
                if (includeOutputs)
                {
                    Include(CompositionVariants.ValidReference(timeline.Id));
                }
                foreach (var edit in lineage.Unmatched)
                {
                    references[CompositionVariants.UnmatchedReference(timeline.Id, edit.BaseVersion)] = edit.BaseVersion;
                }
            }
        }
        if (references.Count == 0)
        {
            return;
        }
        var destination = new ProjectVersions(target);
        var copied = new HashSet<string>();
        var requested = references.Values.ToHashSet();
        var pending = new Queue<string>(requested);
        while (pending.TryDequeue(out var id))
        {
            var path = ManifestPath(id);
            if (!File.Exists(path))
            {
                // 原本就缺失的基线仍保留引用，编辑和保存不能丢掉用户的本地改动。
                continue;
            }
            var manifest = ReadManifest(id);
            AssetCopy.Create(path, destination.ManifestPath(id));
            foreach (var dependency in manifest.Dependencies.Where(item => item.Stored && copied.Add(item.Hash)))
            {
                var blob = ObjectPath(dependency.Hash);
                if (File.Exists(blob))
                {
                    AssetCopy.Create(blob, destination.ObjectPath(dependency.Hash));
                }
            }
            foreach (var basis in Bases(manifest.Document).Where(requested.Add))
            {
                pending.Enqueue(basis);
            }
        }
        JsonFile.Write(destination.IndexPath, references, overwrite: false);

        void Include(string name)
        {
            if (source.TryGetValue(name, out var value))
            {
                references[name] = value;
            }
        }
    }
}
