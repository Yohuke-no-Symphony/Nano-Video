using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>先分配目标位置和稳定标识，预检期间不复制、移动或注册文件。</summary>
public sealed class MediaBindingPlan
{
    private readonly ProjectFile file;
    private readonly Dictionary<string, string> stamps = new(StringComparer.Ordinal);
    private readonly HashSet<string> reserved = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<Guid, string> copies = [];
    private readonly Dictionary<Guid, ProjectAsset> items = [];
    private readonly HashSet<Guid> reused = [];
    private ProjectDocument? discovered;

    public MediaBindingPlan(ProjectFile file)
    {
        this.file = Target = file;
    }

    public ProjectFile Original => file;
    public ProjectFile Target { get; private set; }
    public ProjectAsset? Previous { get; private set; }
    public IReadOnlyCollection<ProjectAsset> Items => items.Values;
    public IReadOnlySet<Guid> Reused => reused;
    public IReadOnlyDictionary<Guid, string> Copies => copies;
    public bool HasChanges => Target.Document != file.Document;

    public ProjectAsset Import(string source, bool link, Guid folderId)
    {
        var document = Target.Document;
        source = Path.GetFullPath(source);
        var existing = document.Assets.FirstOrDefault(a => AssetCatalog.Resolve(file, a) == source);
        if (existing is not null)
        {
            AssetCatalog.VerifyBinding(file, existing);
            reused.Add(existing.Id);
            items[existing.Id] = existing;
            return existing;
        }
        var asset = new ProjectAsset(Guid.NewGuid(), AssetCatalog.Classify(source), source, true);
        if (AssetCatalog.IsProjectPath(file, source))
        {
            AssetDisk.CheckPath(file.DirectoryPath, source);
            var path = AssetDisk.Relative(file, source);
            _ = AssetDisk.Resolve(file.DirectoryPath, path);
            discovered ??= new AssetScan(file).Run(opening: false, reloadDocuments: false).Document;
            var local = discovered.Assets.SingleOrDefault(a => !a.Linked &&
                a.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
            if (local is null || local.Kind != asset.Kind || document.Assets.Any(a => a.Id == local.Id))
            {
                throw AssetMetadata.Invalid(path);
            }
            stamps[source] = AssetDisk.Stamp(source);
            asset = local with { Fingerprint = stamps[source] };
            folderId = AssetFolders.FolderOf(discovered, local);
            var ancestors = new Stack<AssetFolder>();
            var parent = folderId;
            while (parent != AssetFolders.Root && !document.Folders.Any(f => f.Id == parent))
            {
                var directory = discovered.Folders.Single(f => f.Id == parent);
                ancestors.Push(directory);
                parent = directory.ParentId!.Value;
            }
            if (ancestors.Count != 0)
            {
                document = document with { Folders = [.. document.Folders, .. ancestors] };
            }
        }
        else
        {
            asset = Bind(asset, source, link, folderId);
        }
        document = document with { Assets = [.. document.Assets, asset] };
        Target = file with { Document = AssetFolders.MoveAsset(document, asset.Id, folderId) };
        items[asset.Id] = asset;
        return asset;
    }

    public void Relink(ProjectAsset asset, string source, bool link)
    {
        if (HasChanges || !file.Document.Assets.Contains(asset))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("ProjectInvalidAsset"));
        }
        source = Path.GetFullPath(source);
        AssetCatalog.VerifyBinding(file, asset);
        if (AssetCatalog.Resolve(file, asset) == source && asset.Linked == link)
        {
            reused.Add(asset.Id);
            items[asset.Id] = asset;
            return;
        }
        if (link && AssetCatalog.IsProjectPath(file, source))
        {
            throw new InvalidDataException(LanguageCatalog.Get("ProjectInvalidAsset"));
        }
        Previous = asset;
        var replacement = Bind(asset, source, link, AssetFolders.FolderOf(file.Document, asset));
        Replace([replacement]);
    }

    public void Collect()
    {
        if (HasChanges)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("ProjectInvalidAsset"));
        }
        var linked = file.Document.Assets.Where(a => a.Linked).ToArray();
        if (linked.Length != 0)
        {
            Replace(linked.Select(asset => Bind(asset, asset.Path, false, AssetFolders.FolderOf(file.Document, asset))));
        }
    }

    private void Replace(IEnumerable<ProjectAsset> replacements)
    {
        foreach (var asset in replacements)
        {
            items.Add(asset.Id, asset);
        }
        Target = file with
        {
            Document = file.Document with { Assets = file.Document.Assets.Select(a => items.GetValueOrDefault(a.Id, a)).ToArray() }
        };
    }

    private ProjectAsset Bind(ProjectAsset asset, string source, bool link, Guid folderId)
    {
        if (!File.Exists(source))
        {
            throw new FileNotFoundException(LanguageCatalog.Format("AssetRelinkMissing", source), source);
        }
        if (asset.Kind != AssetCatalog.Classify(source))
        {
            throw new InvalidDataException(LanguageCatalog.Get("AssetRelinkTypeMismatch"));
        }
        stamps[source] = AssetDisk.Stamp(source);
        if (link)
        {
            return asset with { Path = source, Linked = true, Fingerprint = null };
        }
        var folder = AssetFolders.RelativePath(file.Document, folderId);
        var relative = AssetDisk.AvailablePath(file.DirectoryPath, folder, Path.GetFileName(source),
            reserve: path => reserved.Add(path.Normalize()) &&
                !file.Document.Assets.Any(a => !a.Linked && a.Path.Equals(path, StringComparison.OrdinalIgnoreCase)));
        copies.Add(asset.Id, source);
        return asset with { Path = relative, Linked = false, Fingerprint = null };
    }

    public void CheckSources()
    {
        foreach (var (path, stamp) in stamps)
        {
            if (!File.Exists(path) || AssetDisk.Stamp(path) != stamp)
            {
                throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", path));
            }
        }
        if (Previous is not null)
        {
            AssetCatalog.VerifyBinding(file, Previous);
        }
    }
}
