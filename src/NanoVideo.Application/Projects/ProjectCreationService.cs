using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class ProjectCreationService
{
    public static string Target(string parent, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parent);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 || name.EndsWith('.') || name != name.Trim())
        {
            throw new ArgumentException(LanguageCatalog.Get("ProjectInvalidNameCharacters"));
        }

        return Path.Combine(Path.GetFullPath(parent), name, name + ".nvproj");
    }

    public static ProjectFile Create(string parent, ProjectDocument document, ProjectFile? original = null)
    {
        document = AssetFolders.Prune(document);
        var path = Target(parent, document.Name);
        var directory = Path.GetDirectoryName(path)!;
        if (Path.Exists(directory))
        {
            throw new IOException(LanguageCatalog.Get("ProjectDestinationExists"));
        }

        Directory.CreateDirectory(parent);
        var stage = Path.Combine(Path.GetFullPath(parent), $".nvproj-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(Path.Combine(stage, "backup"));
            if (original is not null)
            {
                AssetDatabase.CopyBinaryResources(original, stage, document.Resources);
                document = document with
                {
                    Assets = document.Assets.Select(asset => CopyMedia(original, document, stage, asset)).ToArray()
                };
            }
            var temporary = Path.Combine(stage, Path.GetFileName(path));
            var created = ProjectStore.Persist(new(temporary, document));
            if (original is not null)
            {
                new ProjectVersions(original).CopyRetained(created, includeOutputs: true);
            }
            _ = ProjectStore.Open(temporary);
            Directory.Move(stage, directory);
            return created with { Path = path };
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                Directory.Delete(stage, true);
            }
        }
    }

    private static ProjectAsset CopyMedia(ProjectFile original, ProjectDocument document, string stage, ProjectAsset asset)
    {
        var source = AssetCatalog.Resolve(original, asset);
        if (asset.Origin is null)
        {
            return AssetCatalog.Bind(stage, asset, source,
                AssetFolders.RelativePath(document, AssetFolders.FolderOf(document, asset)));
        }
        // A generated file belongs to its source. Preserve its hidden path without creating an independent sidecar.
        if (!AssetDisk.IsImportOutput(asset.Path) || asset.Origin.StableId() != asset.Id)
        {
            throw AssetMetadata.Invalid(asset.Path);
        }
        AssetCatalog.VerifyBinding(original, asset);
        var target = AssetDisk.Resolve(stage, asset.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        AssetCopy.Create(source, target);
        return asset with { Fingerprint = AssetDisk.Stamp(target) };
    }
}
