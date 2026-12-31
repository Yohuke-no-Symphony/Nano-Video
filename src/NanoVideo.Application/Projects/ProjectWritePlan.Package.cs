using NanoVideo.Application.Library;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectWritePlan
{
    public IReadOnlyDictionary<Guid, Guid> ImportedAssets { get; private set; } = new Dictionary<Guid, Guid>();
    public IReadOnlyList<string> ReplacedAssets { get; private set; } = [];

    /// <summary>Returns the pre-import bytes during the afterPublish callback, before staging is released.</summary>
    public string? GetBackupPath(string absolutePath) =>
        changes.TryGetValue(absolutePath, out var change) && File.Exists(change.Backup) ? change.Backup : null;

    /// <summary>Reads a binary dependency from the proposed state while an import is still reversible.</summary>
    public byte[] ReadProposedBinary(ProjectResource resource)
    {
        var path = AssetDisk.Resolve(Result.DirectoryPath, resource.Path);
        return File.ReadAllBytes(StagedBinary(path) ?? path);
    }

    internal string? StagedBinary(string path) =>
        changes.TryGetValue(path, out var item) && item.Revision.StartsWith("media/", StringComparison.Ordinal)
            ? item.Source : null;

    internal static ProjectWritePlan PreparePackage(AssetImportReview review, IReadOnlyDictionary<Guid, Guid> imported,
        Func<ProjectWritePlan, ProjectDocument> project, Action<Guid, Stream> copy, CancellationToken token) =>
        PrepareImport(review.Target, imported, project, (id, temp) =>
        {
            using var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            copy(id, stream);
            stream.Flush(true);
        }, token, review);

    internal static ProjectWritePlan PrepareTemplate(ProjectFile file, IReadOnlyDictionary<Guid, Guid> imported,
        IReadOnlyDictionary<Guid, string> sources) =>
        PrepareImport(file, imported, _ => file.Document, (id, temp) => AssetCopy.Create(sources[id], temp), default);

    private static ProjectWritePlan PrepareImport(ProjectFile target, IReadOnlyDictionary<Guid, Guid> imported,
        Func<ProjectWritePlan, ProjectDocument> project, Action<Guid, string> copy, CancellationToken token,
        AssetImportReview? review = null)
    {
        var plan = new ProjectWritePlan(target, token) { ImportedAssets = imported };
        try
        {
            plan.GuardManifest();
            if (review is not null)
            {
                foreach (var (path, digest) in review.Revisions)
                {
                    if (plan.Watch(path) != digest)
                    {
                        throw plan.Changed(path);
                    }
                }
            }
            var document = project(plan);
            var file = target with { Document = document };
            AssetDatabase.ValidateIndex(file);
            var ids = imported.Values.ToHashSet();
            var payloads = review?.Package.Manifest.Files.ToDictionary(item => item.Id);
            var paths = document.Assets.Select(item => (item.Id, item.Path))
                .Concat(document.Resources.Where(item => !item.IsText).Select(item => (item.Id, item.Path)));
            foreach (var (id, relative) in paths.Where(item => ids.Contains(item.Id)))
            {
                token.ThrowIfCancellationRequested();
                var path = AssetDisk.Resolve(file.DirectoryPath, relative);
                var previous = plan.Watch(path);
                if (review?.Revisions.ContainsKey(path) != true && (previous is not null || plan.Exists(path + ".meta")))
                {
                    throw plan.Changed(path);
                }
                // An alias or named range can change independently of the media bytes.
                if (previous != null && payloads?.GetValueOrDefault(id)?.Digest == previous)
                {
                    continue;
                }
                var temp = plan.StageName();
                copy(id, temp);
                plan.Add(temp, path, previous, false, media: true);
            }
            plan.Result = ProjectStore.Stage(file, plan);
            var parents = document.Resources.Where(item => item.SubAsset is not null)
                .ToDictionary(item => item.Id, item => item.SubAsset!.ParentId);
            var physicalIds = ids.Select(id => parents.GetValueOrDefault(id, id)).ToHashSet();
            plan.ReplacedAssets = AssetDatabase.DescribeAssets(plan.Result.Document)
                .Where(item => physicalIds.Contains(item.Id) && item.Path is not null)
                .Select(item => AssetDisk.Resolve(file.DirectoryPath, item.Path!))
                .Where(path => plan.changes.TryGetValue(path, out var change) && change.Previous is not null).ToArray();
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

    internal void StageVersionFile(string path, string digest, Stream content)
    {
        token.ThrowIfCancellationRequested();
        if (Revision(path) is { } already)
        {
            if (already != digest)
            {
                throw Changed(path);
            }
            return;
        }
        var source = StageName();
        using (var output = new FileStream(source, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            if (AssetPackage.Copy(content, output, token) != digest)
            {
                throw AssetPackage.Conflict(path);
            }
            output.Flush(true);
        }
        Add(source, path, null, false);
    }
}
