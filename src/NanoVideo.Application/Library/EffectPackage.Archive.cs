using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

public sealed partial class EffectPackage
{
    public static EffectPackageManifest Export(ProjectFile source, Guid entryId, string path,
        bool includeInputImages = false, bool overwrite = false, CancellationToken token = default,
        Action? enterCommit = null)
    {
        path = Path.GetFullPath(path);
        if (!path.EndsWith(EXTENSION, StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid(Path.GetFileName(path));
        }
        var selection = Select(ScriptAssets.Normalize(source.Document), entryId, includeInputImages, token);
        var root = selection.Graphs.Single(graph => graph.Id == entryId);
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            var files = new List<EffectPackageFile>();
            EffectPackageManifest manifest;
            using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                void Add(Guid id, string relative, string kind, Stream input, ScriptAsset? script = null)
                {
                    token.ThrowIfCancellationRequested();
                    _ = AssetDisk.Resolve(source.DirectoryPath, relative);
                    using var output = archive.CreateEntry(relative, CompressionLevel.Fastest).Open();
                    files.Add(new(id, relative, kind, Copy(input, output, token), script));
                }
                foreach (var graph in selection.Graphs)
                {
                    using var bytes = new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(graph));
                    Add(graph.Id, graph.Path, "Graph", bytes);
                }
                foreach (var script in selection.Scripts)
                {
                    using var bytes = new MemoryStream(ScriptFiles.utf8.GetBytes(script.Source));
                    Add(script.Id, script.Path!, "Script", bytes, script with { Source = "" });
                }
                foreach (var resource in selection.Resources)
                {
                    using Stream bytes = resource.IsText ? new MemoryStream(ScriptFiles.utf8.GetBytes(resource.Source)) :
                        File.OpenRead(AssetDisk.Resolve(source.DirectoryPath, resource.Path));
                    Add(resource.Id, resource.Path, resource.IsText ? "Resource" : resource.IsFont ? "Font" : "Data", bytes);
                }
                foreach (var asset in selection.Assets)
                {
                    var relative = $"Assets/Textures/{asset.Id:N}/{Path.GetFileName(asset.Path)}";
                    using var bytes = File.OpenRead(AssetCatalog.Resolve(source, asset));
                    Add(asset.Id, relative, "Texture", bytes);
                }
                manifest = new(VERSION, entryId, root.Name, [.. Capabilities(selection)], Inputs(root), [.. files]);
                ValidateManifest(manifest);
                using var stream = archive.CreateEntry(MANIFEST).Open();
                JsonSerializer.Serialize(stream, manifest);
            }
            token.ThrowIfCancellationRequested();
            enterCommit?.Invoke();
            File.Move(temporary, path, overwrite);
            return manifest;
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static EffectPackage Open(string path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        path = Path.GetFullPath(path);
        using var fileStream = File.OpenRead(path);
        var digest = Copy(fileStream, Stream.Null, token);
        fileStream.Position = 0;
        using var archive = new ZipArchive(fileStream, ZipArchiveMode.Read);
        try
        {
            using var stream = (archive.GetEntry(MANIFEST) ?? throw Invalid(MANIFEST)).Open();
            var manifest = JsonSerializer.Deserialize<EffectPackageManifest>(stream) ?? throw Invalid(MANIFEST);
            ValidateManifest(manifest);
            if (archive.Entries.Count != manifest.Files.Length + 1)
            {
                throw Invalid(MANIFEST);
            }
            var graphs = new List<GraphAsset>();
            var scripts = new List<ScriptAsset>();
            var resources = new List<ProjectResource>();
            var images = new List<ProjectAsset>();
            foreach (var file in manifest.Files)
            {
                token.ThrowIfCancellationRequested();
                using var buffer = file.Kind is "Texture" or "Font" or "Data" ? null : new MemoryStream();
                Read(archive, file, buffer ?? Stream.Null, token);
                string Text() => ScriptFiles.utf8.GetString(buffer!.GetBuffer(), 0, (int)buffer.Length);
                switch (file.Kind)
                {
                    case "Graph" when file.Path.EndsWith(".nvgraph", StringComparison.OrdinalIgnoreCase):
                        var graph = JsonSerializer.Deserialize<GraphAsset>(Text()) ?? throw Invalid(file.Path);
                        if (graph.Id != file.Id || graph.Path != file.Path || graph.PackageOriginId is not null ||
                            graph.Graph.Nodes.Any(node => node.ScriptId.HasValue && node.Source != "" ||
                                node.Kind is "Code" or "Draw" or "Shader" && node.ScriptId is null))
                        {
                            throw Invalid(file.Path);
                        }
                        graphs.Add(graph);
                        break;
                    case "Script" when file.Script is { Source: "", SourceHash: null, Missing: false } script &&
                        script.Path == file.Path && script.Id == file.Id:
                        scripts.Add(script with { Source = Text() });
                        break;
                    case "Resource" when new ProjectResource(file.Id, file.Path).IsText:
                        resources.Add(new(file.Id, file.Path, Text()));
                        break;
                    case "Data" when ProjectResource.IsDataExtension(Path.GetExtension(file.Path)):
                    case "Font" when ProjectResource.IsFontExtension(Path.GetExtension(file.Path)):
                        resources.Add(new(file.Id, file.Path));
                        break;
                    case "Texture" when AssetCatalog.CandidateKind(file.Path) == AssetKind.Image:
                        images.Add(new(file.Id, AssetKind.Image, file.Path, false));
                        break;
                    default:
                        throw Invalid(file.Path);
                }
            }
            var contents = ProjectDocument.CreateDefault(manifest.Name) with
            {
                Graphs = [.. graphs], Scripts = [.. scripts], Resources = [.. resources], Assets = [.. images]
            };
            contents = AssetFolders.IncludePaths(ScriptAssets.Normalize(contents), images.Select(item => item.Path));
            ProjectReferences.ValidateGraphFiles(contents.Graphs);
            var selected = Select(contents, manifest.EntryId, true, token);
            var entry = selected.Graphs.Single(graph => graph.Id == manifest.EntryId);
            if (entry.Name != manifest.Name || !Inputs(entry).SequenceEqual(manifest.Inputs) ||
                !Capabilities(selected).SequenceEqual(manifest.Capabilities) ||
                selected.Graphs.Length + selected.Scripts.Length + selected.Assets.Length + selected.Resources.Length != manifest.Files.Length)
            {
                throw Invalid(MANIFEST);
            }
            return new(path, digest, manifest, selected);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or NullReferenceException or
            InvalidOperationException or KeyNotFoundException or NotSupportedException)
        {
            throw new InvalidDataException(Invalid(MANIFEST).Message, error);
        }
    }

    private static void ValidateManifest(EffectPackageManifest manifest)
    {
        if (manifest.Version != VERSION || manifest.EntryId == Guid.Empty || string.IsNullOrWhiteSpace(manifest.Name) ||
            manifest.Files is null || manifest.Inputs is null || manifest.Capabilities is null)
        {
            throw Invalid(MANIFEST);
        }
        _ = ProjectCreationService.Target(".", manifest.Name);
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<Guid> { Guid.Empty, AssetFolders.Root };
        var virtualRoot = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        foreach (var file in manifest.Files)
        {
            if (file is null || string.IsNullOrEmpty(file.Path) || !paths.Add(file.Path.Normalize()) ||
                !ids.Add(file.Id) || (file.Kind == "Script") != (file.Script != null))
            {
                throw Invalid(MANIFEST);
            }
            _ = AssetDisk.Resolve(virtualRoot, file.Path);
        }
    }

    private static void Read(ZipArchive archive, EffectPackageFile file, Stream output, CancellationToken token)
    {
        using var input = (archive.GetEntry(file.Path) ?? throw Invalid(file.Path)).Open();
        if (Copy(input, output, token) != file.Digest)
        {
            throw Invalid(file.Path);
        }
    }

    private static string Copy(Stream input, Stream output, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                var count = input.Read(buffer);
                if (count == 0)
                {
                    return Convert.ToHexString(hash.GetHashAndReset());
                }
                hash.AppendData(buffer, 0, count);
                output.Write(buffer, 0, count);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
