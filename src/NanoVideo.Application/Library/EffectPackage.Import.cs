using System.IO.Compression;
using Microsoft.CodeAnalysis;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Localization;

namespace NanoVideo.Application.Library;

public sealed partial class EffectPackage
{
    internal ProjectWritePlan Prepare(EffectImportReview review, bool reuseIdentical, bool update, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (update && !review.CanUpdate)
        {
            throw new InvalidDataException(LanguageCatalog.Get("EffectPackagePortConflict"));
        }
        using var fileStream = File.OpenRead(archivePath);
        if (Copy(fileStream, Stream.Null, token) != archiveDigest)
        {
            throw Invalid(Path.GetFileName(archivePath));
        }
        fileStream.Position = 0;
        var target = review.Target;
        var document = target.Document;
        var existing = update ? review.Existing : null;
        var table = Manifest.Files.ToDictionary(file => file.Id,
            file => reuseIdentical && review.Reusable.TryGetValue(file.Id, out var id) ? id : Guid.NewGuid());
        if (existing is not null)
        {
            table[Manifest.EntryId] = existing.Id;
        }
        bool Needed(Guid id) => !reuseIdentical || !review.Reusable.ContainsKey(id);
        Guid Map(Guid id) => table.GetValueOrDefault(id, id);
        var folders = AssetFolders.All(document).Select(item => AssetFolders.RelativePath(document, item.Id))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var root = AssetDisk.AvailablePath(target.DirectoryPath, "Assets", Manifest.Name, isFolder: true,
            reserve: path => !folders.Contains(path));
        string Move(string relative) => root + relative["Assets".Length..];
        var names = document.Graphs.Select(graph => graph.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var group = new GroupInstantiation(package, table, table);
        var graphs = document.Graphs.ToList();
        foreach (var graph in package.Graphs.Where(graph => Needed(graph.Id)))
        {
            token.ThrowIfCancellationRequested();
            var replacing = existing != null && graph.Id == Manifest.EntryId;
            var name = graph.Name;
            for (var i = 2; !replacing && !names.Add(name); i++)
            {
                name = $"{graph.Name} {i}";
            }
            var copy = graph with
            {
                Id = Map(graph.Id), Name = replacing ? existing!.Name : name,
                Path = replacing ? existing!.Path : TimelineFiles.RelativeName(
                    Path.GetDirectoryName(Move(graph.Path))!.Replace('\\', '/'), name, ".nvgraph"),
                Graph = group.Clone(graph.Graph, graph.Id, 0, 0), Definition = group.CloneDefinition(graph),
                PackageOriginId = graph.Id == Manifest.EntryId ? Manifest.EntryId : null
            };
            if (replacing)
            {
                graphs[graphs.IndexOf(existing!)] = copy;
            }
            else
            {
                graphs.Add(copy);
            }
        }
        var resources = package.Resources.Where(item => Needed(item.Id)).Select(item => item with
        {
            Id = Map(item.Id), Path = Move(item.Path), Source = LibraryResources.Remap(item, Map), Revision = null
        }).ToArray();
        var images = package.Assets.Where(item => Needed(item.Id)).Select(item => item with
        {
            Id = Map(item.Id), Path = Move(item.Path), Fingerprint = null
        }).ToArray();
        var paths = AssetDatabase.DescribeAssets(document).Where(item => item.Path is not null)
            .ToDictionary(item => item.Id, item => item.Path!);
        var destinations = Manifest.Files.ToDictionary(item => item.Path, item =>
            paths.GetValueOrDefault(Map(item.Id), Move(item.Path)), StringComparer.OrdinalIgnoreCase);
        var scripts = ImportScripts(package.Scripts.Where(script => Needed(script.Id)).ToArray(), table,
            path => destinations.GetValueOrDefault(path, Move(path)),
            $"Copy{Guid.NewGuid():N}", token, validate: true);
        document = AssetFolders.IncludePaths(ScriptAssets.Normalize(document with
        {
            Graphs = [.. graphs], Resources = [.. document.Resources, .. resources],
            Scripts = [.. document.Scripts, .. scripts], Assets = [.. document.Assets, .. images]
        }), images.Select(item => item.Path));
        document = document with
        {
            AssetFolderIds = document.AssetFolderIds.SetItems(images.Select(asset =>
                KeyValuePair.Create(asset.Id, AssetDisk.Folder(document, asset.Path))))
        };
        var binaries = Manifest.Files.Where(file => file.Kind is "Texture" or "Font" or "Data" && Needed(file.Id))
            .ToDictionary(file => Map(file.Id));
        var verify = Manifest.Files.Where(file => file.Kind is "Texture" or "Font" or "Data" && !Needed(file.Id))
            .DistinctBy(file => Map(file.Id)).ToDictionary(file => Map(file.Id), file => file.Digest);
        using var archive = new ZipArchive(fileStream, ZipArchiveMode.Read);
        return ProjectWritePlan.PrepareEffect(target with { Document = document }, binaries.Keys, verify,
            (id, output) => Read(archive, binaries[id], output, token), token);
    }

    private ScriptAsset[] ImportScripts(ScriptAsset[] scripts, Dictionary<Guid, Guid> ids,
        Func<string, string> move, string scope, CancellationToken token, bool validate)
    {
        if (scripts.Length == 0)
        {
            return [];
        }
        var sources = ScriptCopy.ForIsolation(package, ids, scope, token, paths:
            Manifest.Files.ToDictionary(item => item.Path, item => move(item.Path), StringComparer.OrdinalIgnoreCase));
        var isolated = scripts.Select(script =>
        {
            var original = sources.TryGetValue(script.Id, out var text) ? script with { Source = text } : script;
            original = original with { Source = ScriptClassSource.Upgrade(original) };
            return ScriptCopy.Isolate(original, scope) with { Id = ids[script.Id], Path = move(script.Path!), SourceHash = null };
        }).ToArray();
        var code = isolated.Where(item => item.Kind != "Shader").ToArray();
        if (validate && code.Length > 0)
        {
            // Compare diagnostics without loading any user assemblies. The desktop performs its own full build after consent.
            var baseline = VersionDrawResources.Parse(scripts.Where(item => item.Kind != "Shader").ToArray(), token)
                .Compilation.GetDiagnostics(token).Where(item => item.Severity == DiagnosticSeverity.Error)
                .Select(item => (item.Id, Message: item.GetMessage())).ToHashSet();
            var failure = VersionDrawResources.Parse(code, token).Compilation.GetDiagnostics(token)
                .FirstOrDefault(item => item.Severity == DiagnosticSeverity.Error && !baseline.Contains((item.Id, item.GetMessage())));
            if (failure != null)
            {
                throw new InvalidDataException(failure.ToString());
            }
        }
        return isolated;
    }
}
