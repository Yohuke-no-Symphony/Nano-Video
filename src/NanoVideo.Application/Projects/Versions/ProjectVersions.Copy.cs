using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectVersions
{
    // The destination stages a new project. Carry over only versions used by compositions and outputs. Leave queued copies, temporary checks and locks behind.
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
                // Keep references to missing baselines so edits and saves preserve local changes.
                continue;
            }
            var manifest = ReadManifest(id);
            AssetCopy.Create(path, destination.ManifestPath(id));
            foreach (var dependency in manifest.Dependencies.Where(item => copied.Add(item.Hash)))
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
