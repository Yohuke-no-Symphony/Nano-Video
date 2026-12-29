using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectWritePlan
{
    public static ProjectWritePlan PrepareMedia(MediaBindingPlan bindings, bool saveProject,
        CancellationToken token = default)
    {
        var file = bindings.Target;
        var plan = new ProjectWritePlan(file, token);
        try
        {
            token.ThrowIfCancellationRequested();
            plan.GuardManifest();
            bindings.CheckSources();
            AssetDatabase.ValidateIndex(file);
            var prior = bindings.Original.Document;
            foreach (var folder in file.Document.Folders.Where(folder => !prior.Folders.Any(f => f.Id == folder.Id)))
            {
                var path = AssetDisk.Resolve(file.DirectoryPath, AssetFolders.RelativePath(file.Document, folder.Id));
                AssetMetadata.Ensure(file.DirectoryPath, path, folder.Id, "Folder", plan);
            }
            var assets = file.Document.Assets.ToArray();
            for (var i = 0; i < assets.Length; i++)
            {
                var asset = assets[i];
                if (!bindings.Copies.TryGetValue(asset.Id, out var source))
                {
                    if (!asset.Linked && !prior.Assets.Any(a => a.Id == asset.Id))
                    {
                        AssetMetadata.Ensure(file.DirectoryPath, AssetCatalog.Resolve(file, asset), asset.Id, "Media", plan);
                    }
                    continue;
                }
                var path = AssetCatalog.Resolve(file, asset);
                if (plan.Exists(path) || plan.Exists(path + ".meta"))
                {
                    throw plan.Changed(path);
                }
                var temp = plan.StageName();
                AssetCopy.Create(source, temp, token);
                _ = plan.Watch(path);
                plan.Add(temp, path, null, false, media: true);
                assets[i] = asset with { Fingerprint = AssetDisk.Stamp(temp) };
                AssetMetadata.Ensure(file.DirectoryPath, path, asset.Id, "Media", plan);
            }
            var updated = file with { Document = file.Document with { Assets = assets } };
            plan.Result = saveProject ? ProjectStore.Stage(updated, plan) : updated;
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
