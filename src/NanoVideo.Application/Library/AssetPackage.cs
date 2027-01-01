using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Graph;
using NanoVideo.Localization;

namespace NanoVideo.Application.Library;

/// <summary>Transfers a selection from the project asset database together with its stable IDs.</summary>
public sealed partial class AssetPackage
{
    public const string EXTENSION = ".nvpackage";
    private const int VERSION = 1;
    private const string MANIFEST = "package.json";
    private const string FOLDER = nameof(AssetType.Folder);
    private readonly string archivePath;
    private readonly string archiveDigest;
    private readonly ProjectDocument package;

    private AssetPackage(string path, string digest, AssetPackageManifest manifest, ProjectDocument document, bool historicalCode)
    {
        archivePath = path;
        archiveDigest = digest;
        Manifest = manifest;
        package = document;
        ContainsCode = historicalCode || document.Scripts.Any(script => script.Kind != "Shader") ||
            document.Resources.Any(ScriptAssemblyPlan.IsInput);
    }

    public AssetPackageManifest Manifest { get; }
    public bool ContainsCode { get; }

    public static AssetPackageItem[] Select(ProjectFile source, IEnumerable<Guid> roots, bool includeDependencies = true,
        CancellationToken token = default) =>
        SelectFiles(Normalize(source), roots, includeDependencies, token);

    /// <summary>Lists selectable assets without requiring unrelated missing files to be repaired.</summary>
    public static AssetPackageItem[] Browse(ProjectFile source, CancellationToken token = default) =>
        SelectFiles(Normalize(source), [AssetFolders.Root], false, token, browsing: true);

    private static ProjectFile Normalize(ProjectFile file)
    {
        var document = ScriptAssets.Normalize(file.Document);
        if (document.Timelines.Length != 0)
        {
            document = TimelineFiles.Capture(document);
        }
        var scripts = ScriptFiles.PlannedPaths(document, null);
        var sources = ScriptClassSource.UpgradeForProject(document.Scripts);
        document = document with
        {
            Scripts = document.Scripts.Select((script, index) => script with
            {
                Path = scripts[index], Source = sources[index]
            }).ToArray(),
            Graphs = document.Graphs.Select(graph => graph.Path.Length == 0
                ? graph with { Path = TimelineFiles.RelativeName("Assets", graph.Name, ".nvgraph") } : graph).ToArray()
        };
        return file with { Document = AssetFolders.IncludePaths(document, document.Assets.Select(asset => asset.Path)) };
    }

    private static AssetPackageItem[] SelectFiles(ProjectFile file, IEnumerable<Guid> selection,
        bool includeDependencies, CancellationToken token, bool browsing = false)
    {
        token.ThrowIfCancellationRequested();
        var document = file.Document;
        var catalog = AssetDatabase.CreateDirectory(file, token).Assets.ToDictionary(item => item.Id);
        var children = catalog.Values.Where(item => item.Id != AssetFolders.Root).ToLookup(item => item.ParentAssetId ?? item.FolderId);
        var roots = selection.ToHashSet();
        var pending = new Queue<Guid>(roots);
        while (pending.TryDequeue(out var folder))
        {
            token.ThrowIfCancellationRequested();
            foreach (var child in children[folder].Where(child => roots.Add(child.Id)))
            {
                pending.Enqueue(child.Id);
            }
        }
        roots.Remove(AssetFolders.Root);
        if (!browsing && roots.Count == 0)
        {
            throw Invalid(MANIFEST);
        }

        var selected = new Dictionary<Guid, AssetPackageItem>();
        var sources = VersionSource.Enumerate(document).ToDictionary(item => item.Id);
        var assemblies = new Lazy<ScriptAssemblyGroup[]>(() => ScriptAssemblyPlan.Create(document.Scripts, document.Resources));
        pending = new(roots);
        while (pending.TryDequeue(out var id))
        {
            token.ThrowIfCancellationRequested();
            if (selected.ContainsKey(id))
            {
                continue;
            }
            if (!catalog.TryGetValue(id, out var item) || item.Path is null)
            {
                throw Missing(item?.Path ?? id.ToString());
            }
            var dependencies = new HashSet<Guid>();
            if (item.FolderId != AssetFolders.Root)
            {
                pending.Enqueue(item.FolderId);
                dependencies.Add(item.FolderId);
            }
            long length = 0;
            try
            {
                if (item.Missing)
                {
                    throw Missing(item.Path);
                }
                if (item.Type != AssetType.Folder)
                {
                    foreach (var child in Dependencies(document, item, assemblies, token))
                    {
                        if (child == id || child == Guid.Empty || child == AssetFolders.Root)
                        {
                            continue;
                        }
                        if (!catalog.ContainsKey(child))
                        {
                            if (GraphPresets.Find(child) is not null)
                            {
                                continue;
                            }
                            dependencies.Add(child);
                            throw Missing($"{item.Path} ({child})");
                        }
                        if (dependencies.Add(child) && includeDependencies)
                        {
                            pending.Enqueue(child);
                        }
                    }
                    using var data = Payload(file, sources[id], token);
                    length = data.Length;
                }
            }
            catch (Exception error) when (browsing && error is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException)
            {
                length = -1;
            }
            selected.Add(id, new(id, item.Path, item.Type.ToString(), [.. dependencies.Order()], roots.Contains(id), length));
        }
        return [.. selected.Values.OrderBy(item => item.Path, StringComparer.Ordinal)];
    }

    private static IEnumerable<Guid> Dependencies(ProjectDocument document, AssetInfo item,
        Lazy<ScriptAssemblyGroup[]> assemblies, CancellationToken token)
    {
        foreach (var dependency in AssetDatabase.Dependencies(document, item.Id))
        {
            yield return dependency;
        }
        var profile = document.Assets.FirstOrDefault(asset => asset.Id == item.Id)?.ImportProfile ??
            document.Resources.FirstOrDefault(asset => asset.Id == item.Id)?.ImportProfile;
        if (profile is not null)
        {
            foreach (var dependency in DataReferences.Enumerate(profile))
            {
                yield return dependency;
            }
        }
        if (item.Type == AssetType.Script)
        {
            var script = document.Scripts.Single(s => s.Id == item.Id);
            var candidates = document.Scripts;
            if (document.Resources.Any(ScriptAssemblyPlan.IsInput))
            {
                var groups = assemblies.Value;
                var owner = groups.Single(g => g.Scripts.Any(source => source.Id == script.Id));
                // Packages may be imported on another OS. Include sibling variants and libraries reached via P/Invoke.
                var names = owner.Libraries.Select(library => library.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                var plugins = document.Resources.Where(resource => !resource.Missing &&
                    (PluginLibraries.IsNative(resource) || PluginLibraries.IsManaged(resource) && names.Contains(resource.Name)) &&
                    (owner.EditorOnly || !resource.Path.StartsWith(ScriptAsset.EDITOR_DIRECTORY + "/", StringComparison.OrdinalIgnoreCase)));
                foreach (var id in owner.DefinitionIds.Concat(plugins.Concat(owner.AvaloniaResources).Select(resource => resource.Id)))
                {
                    yield return id;
                }
                var dependencies = groups.Where(g => owner.References.Contains(g.Name)).ToArray();
                if (owner.DefinitionIds.Length > 0)
                {
                    // Explicit references require a buildable target even if the selected source uses no symbols from it.
                    foreach (var source in dependencies.SelectMany(group => group.Scripts))
                    {
                        yield return source.Id;
                    }
                }
                candidates = [.. owner.Scripts, .. dependencies.SelectMany(group => group.Scripts)];
            }
            foreach (var id in ScriptBindings.Reachable(candidates, [script], [], explicitOnly: true, token))
            {
                yield return id;
            }
        }
        if (item.Type is AssetType.Shader or AssetType.ShaderInclude)
        {
            var source = item.Type == AssetType.Shader ? document.Scripts.Single(s => s.Id == item.Id).Source :
                document.Resources.Single(r => r.Id == item.Id).Source;
            _ = ShaderIncludes.Expand(document.Resources, item.Path!, source);
        }
    }

    private static Stream Payload(ProjectFile file, VersionSource source, CancellationToken token)
    {
        if (source.Content is not null)
        {
            return new MemoryStream(source.BytesAsync(null, token).GetAwaiter().GetResult(), writable: false);
        }
        var path = AssetDisk.Resolve(file.DirectoryPath, source.Path);
        if (!File.Exists(path))
        {
            throw Missing(source.Path);
        }
        return File.OpenRead(path);
    }

    private static InvalidDataException Invalid(string path) => new(LanguageCatalog.Format("AssetPackageInvalid", path));
    internal static InvalidDataException Missing(string path) => new(LanguageCatalog.Format("AssetPackageMissing", path));
    internal static InvalidDataException Conflict(string path) => new(LanguageCatalog.Format("AssetPackageConflict", path));
}
