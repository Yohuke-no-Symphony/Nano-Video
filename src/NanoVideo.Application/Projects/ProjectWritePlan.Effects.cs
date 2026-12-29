using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectWritePlan
{
    internal string? StagedBinary(string path) =>
        changes.TryGetValue(path, out var item) && item.Revision.StartsWith("media/", StringComparison.Ordinal)
            ? item.Source : null;

    internal static ProjectWritePlan PrepareEffect(ProjectFile file, ICollection<Guid> binaries,
        IReadOnlyDictionary<Guid, string> reused, Action<Guid, Stream> copy, CancellationToken token)
    {
        var plan = new ProjectWritePlan(file, token);
        try
        {
            plan.GuardManifest();
            AssetDatabase.ValidateIndex(file);
            var fingerprints = new Dictionary<Guid, string>();
            var paths = file.Document.Assets.Where(item => !item.Linked).Select(item => (item.Id, item.Path))
                .Concat(file.Document.Resources.Where(item => !item.IsText).Select(item => (item.Id, item.Path)));
            foreach (var (id, relative) in paths)
            {
                token.ThrowIfCancellationRequested();
                if (reused.TryGetValue(id, out var digest))
                {
                    var existing = AssetDisk.Resolve(file.DirectoryPath, relative);
                    if (plan.Watch(existing) != digest)
                    {
                        throw plan.Changed(existing);
                    }
                }
                if (!binaries.Contains(id))
                {
                    continue;
                }
                var path = AssetDisk.Resolve(file.DirectoryPath, relative);
                if (plan.Exists(path) || plan.Exists(path + ".meta"))
                {
                    throw plan.Changed(path);
                }
                var temp = plan.StageName();
                using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    copy(id, stream);
                    stream.Flush(true);
                }
                _ = plan.Watch(path);
                plan.Add(temp, path, null, false, media: true);
                fingerprints.Add(id, AssetDisk.Stamp(temp));
            }
            var document = file.Document with
            {
                Assets = file.Document.Assets.Select(item => fingerprints.TryGetValue(item.Id, out var fingerprint)
                    ? item with { Fingerprint = fingerprint } : item).ToArray()
            };
            plan.Result = ProjectStore.Stage(file with { Document = document }, plan);
            plan.SetManifestRevision();
            plan.PrepareJournal();
            return plan;
        }
        catch
        {
            plan.Dispose();
            throw;
        }
    }
}
