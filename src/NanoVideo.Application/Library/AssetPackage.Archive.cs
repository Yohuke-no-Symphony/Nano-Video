using System.Buffers;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

public sealed partial class AssetPackage
{
    public static AssetPackageManifest Export(ProjectFile source, IEnumerable<Guid> roots, string path,
        bool includeDependencies = true, bool overwrite = false, CancellationToken token = default,
        Action? enterCommit = null, bool expandMembers = true)
    {
        path = Path.GetFullPath(path);
        CheckExtension(path);
        source = Normalize(source);
        var items = SelectFiles(source, roots, includeDependencies, token, expandMembers: expandMembers);
        var document = source.Document;
        var catalog = AssetDatabase.DescribeAssets(document).ToDictionary(item => item.Id);
        var ids = items.Select(item => item.Id).ToHashSet();
        var external = items.SelectMany(item => item.Dependencies).Except(ids).Order()
            .Select(id => AssetPackageReference.Describe(document, id, catalog[id].Path!, catalog[id].Type.ToString())).ToArray();
        var payload = VersionSource.Enumerate(document).ToDictionary(item => item.Id);
        var scripts = document.Scripts.ToDictionary(item => item.Id);
        var media = document.Assets.ToDictionary(item => item.Id);
        var temporary = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            AssetPackageManifest manifest;
            using (var archive = ZipFile.Open(temporary, ZipArchiveMode.Create))
            {
                var files = new List<AssetPackageFile>();
                foreach (var item in items)
                {
                    token.ThrowIfCancellationRequested();
                    var digest = "";
                    if (item.Kind != FOLDER)
                    {
                        using var input = Payload(source, payload[item.Id], token);
                        using var output = archive.CreateEntry(item.Path, CompressionLevel.Fastest).Open();
                        digest = Copy(input, output, token);
                        if (input.Position != item.Length || input.Length != item.Length)
                        {
                            throw Conflict(item.Path);
                        }
                    }
                    var script = scripts.TryGetValue(item.Id, out var code) ? code with { Source = "", SourceHash = null } : null;
                    var asset = media.TryGetValue(item.Id, out var content) ? content with { Fingerprint = null, OffsetSeconds = 0 } : null;
                    var resource = document.Resources.FirstOrDefault(r => r.Id == item.Id);
                    files.Add(new(item.Id, item.Path, item.Kind, item.Dependencies, item.IsRoot, item.Length, digest,
                        script, asset, resource?.Origin, resource?.ImportProfile, resource?.SubAsset));
                }
                new ProjectVersions(source).ExportBases(archive, document.Timelines.Where(t => ids.Contains(t.Id)), token);
                manifest = new(VERSION, [.. files], external,
                    document.Subclips.Where(item => ids.Contains(item.Selection.AssetId)).ToArray());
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

    public static AssetPackage Open(string path, CancellationToken token = default)
    {
        path = Path.GetFullPath(path);
        CheckExtension(path);
        token.ThrowIfCancellationRequested();
        using var stream = File.OpenRead(path);
        var digest = Copy(stream, Stream.Null, token);
        stream.Position = 0;
        try
        {
            using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
            AssetPackageManifest manifest;
            using (var entry = (archive.GetEntry(MANIFEST) ?? throw Invalid(MANIFEST)).Open())
            {
                manifest = JsonSerializer.Deserialize<AssetPackageManifest>(entry) ?? throw Invalid(MANIFEST);
            }
            ValidateManifest(manifest);
            // Older packages catalogued standalone actions as Resource. Upgrade both included files and external
            // requirements before matching them against the current catalog. Keep the payload and digest untouched.
            static bool LegacyAction(string kind, string name) => kind == nameof(AssetType.Resource) &&
                name.EndsWith(".nvanim", StringComparison.OrdinalIgnoreCase);
            manifest = manifest with
            {
                Files = manifest.Files.Select(item => LegacyAction(item.Kind, item.Path)
                    ? item with { Kind = nameof(AssetType.DataAsset) } : item).ToArray(),
                External = manifest.External.Select(item => LegacyAction(item.Kind, item.Path)
                    ? item with { Kind = nameof(AssetType.DataAsset) } : item).ToArray()
            };
            var document = ReadFiles(archive, manifest, token);
            var history = ProjectVersions.ValidateBases(archive, document.Timelines, token);
            if (archive.Entries.Count != 1 + history.Entries + manifest.Files.Count(file => file.Kind != FOLDER))
            {
                throw Invalid(MANIFEST);
            }
            return new(path, digest, manifest, document, history.ContainsCode);
        }
        catch (Exception error) when (error is JsonException or ArgumentException or NullReferenceException or
            InvalidOperationException or KeyNotFoundException or NotSupportedException or FormatException)
        {
            throw new InvalidDataException(Invalid(MANIFEST).Message, error);
        }
    }

    private static ProjectDocument ReadFiles(ZipArchive archive, AssetPackageManifest manifest, CancellationToken token)
    {
        var timelines = new List<TimelineDocument>();
        var graphs = new List<GraphAsset>();
        var scripts = new List<ScriptAsset>();
        var resources = new List<ProjectResource>();
        var assets = new List<ProjectAsset>();
        var folders = new List<AssetFolder>();
        var paths = manifest.Files.ToDictionary(file => file.Path, StringComparer.OrdinalIgnoreCase);
        foreach (var file in manifest.Files)
        {
            token.ThrowIfCancellationRequested();
            var extension = Path.GetExtension(file.Path).ToLowerInvariant();
            var resource = new ProjectResource(file.Id, file.Path)
            {
                Origin = file.Origin, ImportProfile = file.ImportProfile, SubAsset = file.SubAsset
            };
            var type = Enum.Parse<AssetType>(file.Kind);
            if (type == AssetType.Folder)
            {
                var parent = Parent(file.Path);
                folders.Add(new(file.Id, parent == "Assets" ? AssetFolders.Root : paths[parent].Id, Path.GetFileName(file.Path)));
                continue;
            }
            using var buffer = type is AssetType.Timeline or AssetType.Graph or AssetType.Script or AssetType.Shader ||
                resource.IsText ? new MemoryStream() : null;
            Read(archive, file, buffer ?? Stream.Null, token);
            if (extension == ".nvasset" && (type == AssetType.Midi) !=
                (DataAssetDocument.Parse(Text())?.TypeId == EventScoreAsset.TYPE_ID))
            {
                throw Invalid(file.Path);
            }
            string Text() => ScriptFiles.utf8.GetString(buffer!.GetBuffer(), 0, (int)buffer.Length);
            switch (type)
            {
                case AssetType.Graph when extension == ".nvgraph":
                    using (var json = JsonDocument.Parse(Text()))
                    {
                        var graph = JsonFile.Read<GraphAsset>(json.RootElement);
                        if (graph.Id != file.Id || graph.Path != file.Path ||
                            graph.Graph.Nodes.Any(n => n.ScriptId.HasValue && n.Source != "" ||
                                n.Kind is "Code" or "Draw" or "Shader" && n.ScriptId is null))
                        {
                            throw Invalid(file.Path);
                        }
                        graphs.Add(graph);
                    }
                    break;
                case AssetType.Timeline when extension == ".nvtimeline":
                    using (var json = JsonDocument.Parse(Text()))
                    {
                        var line = JsonFile.Read<TimelineDocument>(json.RootElement);
                        if (line.Id != file.Id || line.Path != file.Path || line.Sequence.Tracks is null)
                        {
                            throw Invalid(file.Path);
                        }
                        timelines.Add(line);
                    }
                    break;
                case AssetType.Script or AssetType.Shader when file.Script is { Source: "", SourceHash: null, Missing: false } script &&
                    script.Id == file.Id && script.Path == file.Path && ScriptFiles.Extension(script) == extension &&
                    (type == AssetType.Shader) == (script.Kind == "Shader"):
                    scripts.Add(script with { Source = Text() });
                    break;
                case AssetType.Audio or AssetType.Midi or AssetType.Image or AssetType.Video when
                    file.Media is { Fingerprint: null, OffsetSeconds.TotalSeconds: 0 } media && media.Id == file.Id && media.Path == file.Path &&
                    media.Kind.ToString() == file.Kind && media.Kind == AssetCatalog.CandidateKind(file.Path):
                    assets.Add(media);
                    break;
                case AssetType.DataAsset when extension == ".nvasset" && DataAssetDocument.Parse(Text())?.TypeId == RigMask.TYPE_ID:
                case AssetType.DataAsset when AssetDatabase.RigDataType(extension) is not null:
                case AssetType.Resource when RigResources.Recognizes(extension) && AssetDatabase.RigDataType(extension) is null:
                case AssetType.Material when extension == ".nvmat":
                case AssetType.TextStyle when extension == ".nvstyle":
                    if (AssetDatabase.EmbeddedId(extension, Text()) != file.Id)
                    {
                        throw Invalid(file.Path);
                    }
                    resource = resource with { Source = Text() };
                    if (SubAssetStorage.Unpack(resource) is not [var parentResource] || parentResource != resource)
                    {
                        throw Invalid(file.Path);
                    }
                    resources.Add(resource);
                    break;
                case AssetType.DataAsset when extension == ".nvasset":
                case AssetType.Resource when extension is ".axaml" or ".asmdef" or ".asmref":
                case AssetType.ShaderInclude when extension == ".hlsli":
                    resources.Add(resource with { Source = Text() });
                    break;
                case AssetType.TextAsset when resource.IsTextAsset:
                case AssetType.Font when resource.IsFont:
                case AssetType.Resource when OtherResource(extension):
                    resources.Add(resource);
                    break;
                default:
                    throw Invalid(file.Path);
            }
        }
        var mediaById = assets.ToDictionary(item => item.Id);
        var ranges = new HashSet<Guid>();
        if (manifest.Subclips.Any(clip => clip.Id == Guid.Empty || !ranges.Add(clip.Id) ||
            !mediaById.TryGetValue(clip.Selection.AssetId, out var asset) || !clip.Selection.Accepts(asset)))
        {
            throw Invalid(MANIFEST);
        }
        var document = ProjectDocument.CreateDefault("Package") with
        {
            Timelines = [.. timelines], Graphs = [.. graphs], Assets = [.. assets], Folders = [.. folders],
            Scripts = [.. scripts], Resources = [.. resources], Subclips = manifest.Subclips
        };
        return timelines.Count == 0 ? document : TimelineFiles.Activate(document, timelines[0].Id);
    }

    private static bool OtherResource(string extension)
    {
        if (RigResources.Recognizes(extension) || extension is ".nvtimeline" or ".nvgraph" or ".cs" or ".hlsl" or ".hlsli" or ".nvmat" or ".nvstyle" ||
            ProjectResource.IsFontExtension(extension))
        {
            return false;
        }
        try
        {
            _ = AssetCatalog.CandidateKind("resource" + extension);
            return false;
        }
        catch (NotSupportedException)
        {
            return true;
        }
    }

    private static void ValidateManifest(AssetPackageManifest manifest)
    {
        if (manifest.Version != VERSION || manifest.Files is not { Length: > 0 } || manifest.External is null ||
            manifest.Subclips is null || !manifest.Files.Any(file => file.IsRoot))
        {
            throw Invalid(MANIFEST);
        }
        var paths = new Dictionary<string, Guid>(StringComparer.OrdinalIgnoreCase);
        var ids = new HashSet<Guid> { Guid.Empty, AssetFolders.Root };
        var root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        void Validate(Guid id, string path, string kind)
        {
            if (string.IsNullOrWhiteSpace(path) || !paths.TryAdd(path.Normalize(), id) || !ids.Add(id) ||
                !Enum.TryParse<AssetType>(kind, out var type) || !Enum.IsDefined(type) || type.ToString() != kind ||
                path.Split('/').Any(part => part != part.Trim() || part.EndsWith('.') || part.Any(char.IsControl)))
            {
                throw Invalid(path);
            }
            _ = AssetDisk.Resolve(root, path);
        }
        foreach (var file in manifest.Files)
        {
            Validate(file.Id, file.Path, file.Kind);
            if (file.Dependencies is null || file.Dependencies.Distinct().Count() != file.Dependencies.Length ||
                file.Length < 0 || (file.Kind == FOLDER ? file.Length != 0 || file.Digest != "" : !IsDigest(file.Digest)) ||
                (file.Kind is "Script" or "Shader") != (file.Script is not null) ||
                (file.Kind is "Image" or "Audio" or "Midi" or "Video") != (file.Media is not null))
            {
                throw Invalid(file.Path);
            }
        }
        foreach (var reference in manifest.External)
        {
            Validate(reference.Id, reference.Path, reference.Kind);
            if (reference.Ports is null || reference.Ports.Any(port => port is null ||
                string.IsNullOrEmpty(port.Id) || port.Type is null) ||
                (reference.Kind == "Graph") != reference.GraphKind.HasValue ||
                (reference.Kind is "Script" or "Shader") != (reference.ScriptKind != null))
            {
                throw Invalid(reference.Path);
            }
        }
        var folders = manifest.Files.Where(file => file.Kind == FOLDER).ToDictionary(file => file.Path, file => file.Id);
        var containers = manifest.Files.Where(file => file.SubAsset is null && file.Kind != FOLDER)
            .Select(file => (file.Id, file.Path)).Concat(manifest.External.Where(item => item.Kind != FOLDER)
                .Select(item => (item.Id, item.Path))).ToDictionary(item => item.Id, item => item.Path);
        ids.Remove(Guid.Empty);
        ids.Remove(AssetFolders.Root);
        foreach (var file in manifest.Files)
        {
            var parent = Parent(file.Path);
            var origin = file.Origin ?? file.Media?.Origin;
            if (AssetDisk.IsImportOutput(file.Path) != (origin is not null) ||
                file.Origin is not null && file.Kind != nameof(AssetType.DataAsset) ||
                origin is not null && (origin.ParentId == Guid.Empty || string.IsNullOrWhiteSpace(origin.Name) ||
                    string.IsNullOrWhiteSpace(origin.Key) || origin.StableId() != file.Id ||
                    !file.Dependencies.Contains(origin.ParentId) || origin.Dependencies is null ||
                    origin.Dependencies.Except(file.Dependencies).Any()))
            {
                throw Invalid(file.Path);
            }
            if (file.Dependencies.Any(id => !ids.Contains(id) || id == file.Id))
            {
                throw Invalid(file.Path);
            }
            if (file.SubAsset is { } member)
            {
                if (file.Kind != nameof(AssetType.DataAsset) || !file.Dependencies.Contains(member.ParentId) ||
                    !containers.TryGetValue(member.ParentId, out var container))
                {
                    throw Invalid(file.Path);
                }
                SubAssetStorage.Validate(new(member.ParentId, container),
                    new(file.Id, file.Path) { SubAsset = member, Origin = origin });
            }
            else if (parent != "Assets" && (!folders.TryGetValue(parent, out var folder) || !file.Dependencies.Contains(folder)))
            {
                throw Invalid(file.Path);
            }
        }
    }

    private static string Parent(string relative) => relative[..relative.LastIndexOf('/')];

    private static void CheckExtension(string path)
    {
        if (!path.EndsWith(EXTENSION, StringComparison.OrdinalIgnoreCase))
        {
            throw Invalid(Path.GetFileName(path));
        }
    }

    private static bool IsDigest(string value) => value is { Length: 64 } && value.All(char.IsAsciiHexDigitUpper);

    private static void Read(ZipArchive archive, AssetPackageFile file, Stream output, CancellationToken token)
    {
        var entry = archive.GetEntry(file.Path) ?? throw Missing(file.Path);
        using var input = entry.Open();
        if (entry.Length != file.Length || Copy(input, output, token) != file.Digest)
        {
            throw Invalid(file.Path);
        }
    }

    internal static string Copy(Stream input, Stream output, CancellationToken token)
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
