using System.Text.Json;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>Manages folders, project documents, source files and binaries under Assets.</summary>
public static partial class AssetDatabase
{
    internal static ProjectFile Load(ProjectFile file, CancellationToken token, Action<int, int, string>? progress) =>
        new AssetScan(file).Run(opening: true, reloadDocuments: true, token, progress);

    public static ProjectFile Refresh(ProjectFile file, bool reloadDocuments = true, Action<string>? metadataCreated = null) =>
        Refresh(file, reloadDocuments, metadataCreated, null);

    internal static ProjectFile Refresh(ProjectFile file, bool reloadDocuments, Action<string>? metadataCreated,
        Action<int, int, string>? progress)
    {
        var updated = new AssetScan(file).Run(opening: false, reloadDocuments, progress: progress);
        WriteMetadata(updated, metadataCreated);
        return updated;
    }

    public static void WriteMetadata(ProjectFile file, Action<string>? metadataCreated = null) =>
        WriteMetadata(file, metadataCreated, null);

    internal static void WriteMetadata(ProjectFile file, Action<string>? metadataCreated, ProjectWritePlan? plan,
        bool updateExisting = true)
    {
        var entries = ValidateIndex(file);
        foreach (var (path, metadata) in entries)
        {
            if (AssetDisk.IsImportOutput(path))
            {
                continue;
            }
            var full = AssetDisk.Resolve(file.DirectoryPath, path);
            if (AssetMetadata.Ensure(file.DirectoryPath, full, metadata.Id, metadata.Kind, plan, metadata, updateExisting))
            {
                metadataCreated?.Invoke(full + ".meta");
            }
        }
    }

    internal static Dictionary<string, AssetMetadata> ValidateIndex(ProjectFile file, bool checkDisk = true)
    {
        var document = file.Document;
        var entries = new Dictionary<string, AssetMetadata>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<Guid> { Guid.Empty, AssetFolders.Root };
        void Register(string? relative, Guid id, string kind, string? extension = null, AssetOrigin? origin = null)
        {
            if (!ids.Add(id))
            {
                throw AssetMetadata.Invalid(relative ?? "");
            }
            if (string.IsNullOrEmpty(relative))
            {
                return;
            }
            var path = AssetDisk.Resolve(file.DirectoryPath, relative);
            if (AssetDisk.IsImportOutput(relative) != (origin is not null) ||
                !entries.TryAdd(relative, new(id, kind)) || extension is not null &&
                !Path.GetExtension(relative).Equals(extension, StringComparison.OrdinalIgnoreCase))
            {
                throw AssetMetadata.Invalid(relative);
            }
            if (checkDisk && Path.Exists(path))
            {
                AssetMetadata.Check(file.DirectoryPath, path, id, kind);
            }
        }

        foreach (var folder in document.Folders)
        {
            Register(AssetFolders.RelativePath(document, folder.Id), folder.Id, "Folder");
        }
        foreach (var item in document.Assets)
        {
            Register(item.Path, item.Id, "Media", origin: item.Origin);
            entries[item.Path] = new(item.Id, "Media") { ImportProfile = item.ImportProfile, ImportSettings = item.ImportSettings };
        }
        foreach (var script in document.Scripts)
        {
            Register(script.Path, script.Id, script.Kind == "Shader" ? "Shader" : "Script", ScriptFiles.Extension(script));
        }
        var parents = ParentResources(document.Resources);
        foreach (var resource in document.Resources)
        {
            if (string.IsNullOrEmpty(resource.Path) || resource.Extension is ".hlsl" or ".cs" or ".nvgraph" or ".nvtimeline")
            {
                throw AssetMetadata.Invalid(resource.Path);
            }
            if (resource.SubAsset is { } member)
            {
                if (!ids.Add(resource.Id) || !parents.TryGetValue(member.ParentId, out var parent))
                {
                    throw AssetMetadata.Invalid(resource.Path);
                }
                SubAssetStorage.Validate(parent, resource);
                continue;
            }
            Register(resource.Path, resource.Id, "Resource", resource.Origin is null ? null : ".nvasset", resource.Origin);
            entries[resource.Path] = new(resource.Id, "Resource") { ImportProfile = resource.ImportProfile };
        }
        if (document.Timelines.Length == 0)
        {
            foreach (var item in document.TimelineFiles)
            {
                Register(item.Path, item.Id, "Timeline", ".nvtimeline");
            }
            foreach (var item in document.GraphFiles)
            {
                Register(item.Path, item.Id, "Graph", ".nvgraph");
            }
        }
        else
        {
            foreach (var item in document.Timelines)
            {
                Register(item.Path, item.Id, "Timeline", ".nvtimeline");
            }
            foreach (var item in document.Graphs)
            {
                Register(item.Path, item.Id, "Graph", ".nvgraph");
            }
        }
        return entries;
    }

    private static Dictionary<Guid, ProjectResource> ParentResources(IEnumerable<ProjectResource> resources)
    {
        var parents = new Dictionary<Guid, ProjectResource>();
        foreach (var resource in resources)
        {
            if (resource.SubAsset is null && !parents.TryAdd(resource.Id, resource))
            {
                throw AssetMetadata.Invalid(resource.Path);
            }
        }
        return parents;
    }

    public static ProjectFile SaveResources(ProjectFile file)
    {
        using var plan = ProjectWritePlan.PrepareResources(file);
        return plan.Commit();
    }

    internal static ProjectFile SaveResources(ProjectFile file, ProjectWritePlan plan)
    {
        file = plan.StageFonts(file);
        var resources = file.Document.Resources.ToArray();
        var parents = ParentResources(resources);
        var children = resources.Where(r => r.SubAsset is not null).ToLookup(r => r.SubAsset!.ParentId);
        var writes = new List<(string Path, string Source, string? Previous)>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<Guid> { Guid.Empty, AssetFolders.Root };
        for (var i = 0; i < resources.Length; i++)
        {
            var item = resources[i];
            if (!names.Add(item.Path.Normalize()) || !ids.Add(item.Id))
            {
                throw AssetMetadata.Invalid(item.Path);
            }
            if (item.Missing || item.Origin is not null && !item.IsText)
            {
                continue;
            }
            if (item.SubAsset is { } member)
            {
                if (!parents.TryGetValue(member.ParentId, out var parent))
                {
                    throw AssetMetadata.Invalid(item.Path);
                }
                SubAssetStorage.Validate(parent, item);
                resources[i] = item with { Revision = ScriptFiles.Hash(item.Source) };
                continue;
            }
            var path = AssetDisk.Resolve(file.DirectoryPath, item.Path);
            AssetMetadata.Check(file.DirectoryPath, path, item.Id, "Resource");
            if (!item.IsText)
            {
                var binary = plan.StagedBinary(path) ?? path;
                resources[i] = item with { Missing = !File.Exists(binary), Revision = File.Exists(binary) ? AssetDisk.Stamp(binary) : null };
                continue;
            }
            if (item.Origin is not null && (!AssetDisk.IsImportOutput(item.Path) || item.Origin.StableId() != item.Id))
            {
                throw AssetMetadata.Invalid(item.Path);
            }
            if (EmbeddedId(item.Extension, item.Source) is { } id && id != item.Id)
            {
                throw AssetMetadata.Invalid(item.Path);
            }
            var diskRevision = plan.Watch(path);
            var source = SubAssetStorage.Pack(item, children[item.Id]);
            var expected = ScriptFiles.Hash(source);
            // Watch already hashed the file. Only decode it when the encoding or content may differ.
            var actual = diskRevision == expected ? diskRevision : ReadHash(path);
            if (actual != expected)
            {
                if (actual != item.Revision && (actual is not null || File.Exists(file.Path)))
                {
                    throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", item.Path));
                }
                writes.Add((path, source, actual));
            }
            if (item.Revision != expected)
            {
                resources[i] = item with { Revision = expected };
            }
        }
        foreach (var (path, source, previous) in writes)
        {
            plan.WriteText(path, source, previous);
        }
        foreach (var item in resources.Where(r => !r.Missing && r.Origin is null && r.SubAsset is null))
        {
            AssetMetadata.Ensure(file.DirectoryPath, AssetDisk.Resolve(file.DirectoryPath, item.Path), item.Id, "Resource", plan,
                new(item.Id, "Resource") { ImportProfile = item.ImportProfile });
        }
        return file with { Document = file.Document with { Resources = resources } };
    }

    internal static string? RigDataType(string extension) => extension switch
    {
        ".nvanim" => RigAnimation.TYPE_ID,
        ".nvcontroller" => RigAnimator.TYPE_ID,
        _ => null
    };

    internal static Guid? EmbeddedId(string extension, string source)
    {
        if (extension == ".nvasset" && DataAssetDocument.Parse(source) is { TypeId: RigMask.TYPE_ID } mask &&
            mask.Data.TryGetProperty("Id", out var maskId) && maskId.ValueKind == JsonValueKind.String && maskId.TryGetGuid(out var embedded))
        {
            return embedded;
        }
        if (extension is ".nvmat" or ".nvstyle" || RigResources.Recognizes(extension))
        {
            try
            {
                var type = RigDataType(extension);
                using var json = type is null ? JsonDocument.Parse(source) : null;
                var content = type is null ? json!.RootElement : RigMotionData.Read(source, type).Data;
                if (content.ValueKind == JsonValueKind.Object && content.TryGetProperty("Id", out var id) &&
                    id.ValueKind == JsonValueKind.String && id.TryGetGuid(out var value))
                {
                    return value;
                }
            }
            catch (JsonException)
            {
                // Let the editor open the project and report syntax errors on the resource.
            }
        }
        return null;
    }

    private static string? ReadHash(string path) => File.Exists(path)
        ? ScriptFiles.Hash(File.ReadAllText(path, ScriptFiles.utf8)) : null;

    internal static bool HasExternalChanges(ProjectFile file) =>
        file.Document.Resources.Any(r => r.IsText && !r.Missing && r.SubAsset is null && r.Revision is not null &&
            ReadHash(AssetDisk.Resolve(file.DirectoryPath, r.Path)) != r.Revision);

    internal static void CopyBinaryResources(ProjectFile source, string destination, IEnumerable<ProjectResource> resources)
    {
        foreach (var item in resources.Where(r => !r.Missing && !r.IsText))
        {
            var target = AssetDisk.Resolve(destination, item.Path);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            AssetCopy.Create(AssetDisk.Resolve(source.DirectoryPath, item.Path), target);
        }
    }
}
