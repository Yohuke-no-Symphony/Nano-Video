using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>Allocates destinations and stable IDs during preflight without copying, moving or registering files.</summary>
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

    public ProjectAsset Import(string source, Guid folderId)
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
        var kind = AssetCatalog.Classify(source);
        var asset = new ProjectAsset(Guid.NewGuid(), kind, source) { ImportSettings = document.Defaults.For(kind) };
        if (AssetCatalog.IsProjectPath(file, source))
        {
            AssetDisk.CheckPath(file.DirectoryPath, source);
            var path = AssetDisk.Relative(file, source);
            _ = AssetDisk.Resolve(file.DirectoryPath, path);
            discovered ??= new AssetScan(file).Run(opening: false, reloadDocuments: false).Document;
            var local = discovered.Assets.SingleOrDefault(a => a.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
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
            asset = Bind(asset, source, folderId);
        }
        document = document with { Assets = [.. document.Assets, asset] };
        Target = file with { Document = AssetFolders.MoveAsset(document, asset.Id, folderId) };
        items[asset.Id] = asset;
        return asset;
    }

    public ProjectAsset Extract(ProjectAsset asset, Guid folderId)
    {
        if (HasChanges || asset.Origin is null || !file.Document.Assets.Contains(asset))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("ProjectInvalidAsset"));
        }
        AssetCatalog.VerifyBinding(file, asset);
        var source = AssetCatalog.Resolve(file, asset);
        var name = Path.GetFileNameWithoutExtension(asset.Origin.Name) + Path.GetExtension(source);
        var copy = Bind(asset with { Id = Guid.NewGuid(), Origin = null, ImportProfile = null, Alias = null },
            source, folderId, name);
        var document = file.Document with { Assets = [.. file.Document.Assets, copy] };
        Target = file with { Document = AssetFolders.MoveAsset(document, copy.Id, folderId) };
        items.Add(copy.Id, copy);
        return copy;
    }

    public void Relink(ProjectAsset asset, string source)
    {
        if (HasChanges || !file.Document.Assets.Contains(asset))
        {
            throw new InvalidOperationException(LanguageCatalog.Get("ProjectInvalidAsset"));
        }
        source = Path.GetFullPath(source);
        AssetCatalog.VerifyBinding(file, asset);
        if (AssetCatalog.Resolve(file, asset) == source)
        {
            reused.Add(asset.Id);
            items[asset.Id] = asset;
            return;
        }
        Previous = asset;
        var replacement = Bind(asset, source, AssetFolders.FolderOf(file.Document, asset));
        items.Add(asset.Id, replacement);
        Target = file with
        {
            Document = file.Document with { Assets = file.Document.Assets.Select(a => items.GetValueOrDefault(a.Id, a)).ToArray() }
        };
    }

    private ProjectAsset Bind(ProjectAsset asset, string source, Guid folderId, string? name = null)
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
        var folder = AssetFolders.RelativePath(file.Document, folderId);
        var relative = AssetDisk.AvailablePath(file.DirectoryPath, folder, name ?? Path.GetFileName(source),
            reserve: path => reserved.Add(path.Normalize()) &&
                !file.Document.Assets.Any(a => a.Path.Equals(path, StringComparison.OrdinalIgnoreCase)));
        copies.Add(asset.Id, source);
        return asset with { Path = relative, Fingerprint = null };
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
