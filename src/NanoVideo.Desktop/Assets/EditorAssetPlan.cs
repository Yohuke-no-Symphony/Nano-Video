using System.Security.Cryptography;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.Workbench;

namespace NanoVideo.Desktop.Assets;

// The script supplies IDs and proposed values only. Resolve every source against the host's captured document.
internal sealed class EditorAssetPlan
{
    private readonly ProjectFile original;
    private readonly ProjectDocument proposed;
    private readonly Dictionary<string, string> originals = [];
    private readonly Dictionary<Guid, (string Path, string? Source, string? Text)> writes = [];
    private readonly List<string> directories = [];
    private readonly HashSet<string> removed = [];

    internal EditorAssetPlan(ProjectFile file, EditorAssetEdit[] edits)
    {
        if (edits.Length == 0)
        {
            throw Invalid();
        }
        original = file;
        var document = file.Document;
        var members = document.Resources.Where(item => item.SubAsset is not null).ToLookup(item => item.SubAsset!.ParentId);
        // Resolve all copied IDs before rewriting references, even if a controller precedes its rig in the batch.
        var mapped = edits.Where(edit => edit is { Operation: EditorAssetOperation.Copy })
            .SelectMany(edit => members[edit.Id].Select(item => item.Id).Append(edit.Id))
            .Distinct().ToDictionary(id => id, _ => Guid.NewGuid());
        var copies = new Lazy<ProjectSelectionCopy>(() => new(file.Document, mapped));
        var folders = AssetFolders.All(document).ToDictionary(folder => AssetFolders.RelativePath(document, folder.Id),
            folder => folder.Id, StringComparer.OrdinalIgnoreCase);
        var catalog = AssetDatabase.DescribeAssets(document);
        var ids = catalog.Select(item => item.Id).Append(Guid.Empty).ToHashSet();
        var occupied = catalog.Where(item => item.Path is not null)
            .Select(item => item.Path!.Normalize()).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var touched = new HashSet<Guid>();
        var descriptions = new List<string>();
        foreach (var edit in edits)
        {
            if (edit is null || edit.Id == Guid.Empty || !Enum.IsDefined(edit.Operation) ||
                (edit.Operation is EditorAssetOperation.SaveText or EditorAssetOperation.Delete) != (edit.Path is null) ||
                (edit.Operation is EditorAssetOperation.CreateText or EditorAssetOperation.SaveText) != (edit.Text is not null))
            {
                throw Invalid();
            }
            var create = edit.Operation is EditorAssetOperation.CreateText or EditorAssetOperation.CreateFolder;
            var source = create ? null : file.Document.Resources.SingleOrDefault(item => item.Id == edit.Id &&
                !item.Missing && item.Origin is null && item.SubAsset is null);
            var score = edit.Operation == EditorAssetOperation.SaveText ? file.Document.Assets.SingleOrDefault(item =>
                item.Id == edit.Id && item.Kind == AssetKind.Midi && item.Origin is null &&
                item.Path.EndsWith(".nvasset", StringComparison.OrdinalIgnoreCase)) : null;
            if (score is not null)
            {
                var location = AssetCatalog.Resolve(file, score);
                AssetCatalog.VerifyBinding(file, score);
                if (AssetDisk.Stamp(location) != score.Fingerprint)
                {
                    throw Changed(location);
                }
                source = new(score.Id, score.Path, File.ReadAllText(location));
            }
            if (create ? !ids.Add(edit.Id) : source is null || !touched.Add(edit.Id))
            {
                throw Invalid();
            }
            var path = edit.Operation is EditorAssetOperation.SaveText or EditorAssetOperation.Delete
                ? source!.Path : edit.Path ?? throw Invalid();
            var target = AssetDisk.Resolve(file.DirectoryPath, path);
            AssetDisk.CheckPath(file.DirectoryPath, target + ".meta");
            var parent = path[..path.LastIndexOf('/')];
            var name = Path.GetFileName(path);
            if (!folders.TryGetValue(parent, out var folderId) || name.StartsWith('.') || name != name.Trim() ||
                name.Any(char.IsControl) || path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
            {
                throw Invalid();
            }
            if (edit.Operation is not (EditorAssetOperation.SaveText or EditorAssetOperation.Delete) &&
                (!occupied.Add(path.Normalize()) || Path.Exists(target) || Path.Exists(target + ".meta")))
            {
                throw new IOException(UiLanguage.Get("AssetFileExists"));
            }
            var label = UiLanguage.Get("AssetProposal." + edit.Operation);
            descriptions.Add(label + "  " + (source is not null && source.Path != path ? source.Path + " → " : "") + path);
            if (edit.Operation == EditorAssetOperation.CreateFolder)
            {
                folders.Add(path, edit.Id);
                directories.Add(path);
                document = document with { Folders = [.. document.Folders, new(edit.Id, folderId, Path.GetFileName(path))] };
                continue;
            }
            var resource = new ProjectResource(edit.Operation == EditorAssetOperation.Copy ? mapped[edit.Id] : edit.Id, path);
            var children = members[edit.Id].ToArray();
            string? previous = null;
            if (!resource.IsText && !resource.IsFont && !ProjectResource.IsDataExtension(resource.Extension))
            {
                throw Invalid();
            }
            if (source is not null)
            {
                var full = AssetDisk.Resolve(file.DirectoryPath, source.Path);
                AssetDisk.CheckPath(file.DirectoryPath, full + ".meta");
                if (source.Extension != resource.Extension || !File.Exists(full) || !File.Exists(full + ".meta"))
                {
                    throw Invalid();
                }
                var metadata = JsonFile.Read<JsonElement>(full + ".meta");
                if (metadata.ValueKind != JsonValueKind.Object ||
                    !metadata.TryGetProperty("Id", out var key) || key.ValueKind != JsonValueKind.String ||
                    !key.TryGetGuid(out var actual) || actual != source.Id ||
                    !metadata.TryGetProperty("Kind", out var kind) || kind.ValueKind != JsonValueKind.String ||
                    !kind.ValueEquals(score is null ? "Resource" : "Media"))
                {
                    throw Invalid();
                }
                originals[full] = Digest(full);
                originals[full + ".meta"] = Digest(full + ".meta");
                previous = source.IsText ? SubAssetStorage.Pack(source, children) : null;
                if (source.IsText && File.ReadAllText(full) != previous ||
                    !source.IsText && source.Revision is not null && source.Revision != Stamp(full))
                {
                    throw Changed(full);
                }
                if (edit.Operation != EditorAssetOperation.Copy)
                {
                    removed.Add(full);
                    if (score is null)
                    {
                        document = document with
                        {
                            Resources = document.Resources.Where(item => item.Id != source.Id && item.SubAsset?.ParentId != source.Id)
                                .ToArray()
                        };
                    }
                }
            }
            if (edit.Operation == EditorAssetOperation.Delete)
            {
                continue;
            }
            string? text = null;
            if (edit.Operation is EditorAssetOperation.CreateText or EditorAssetOperation.SaveText)
            {
                text = edit.Text ?? throw Invalid();
                if (!resource.IsText && (resource.IsFont || resource.Extension == ".bin"))
                {
                    throw Invalid();
                }
                if (resource.Extension == ".nvasset")
                {
                    var data = DataAssetDocument.Parse(text) ?? throw Invalid();
                    if (source is not null && DataAssetDocument.Parse(source.Source)?.TypeId != data.TypeId)
                    {
                        throw Invalid();
                    }
                    if (data.TypeId == EventScoreAsset.TYPE_ID)
                    {
                        data.Read<EventScoreAsset>().Validate();
                        if (score is null && !create)
                        {
                            throw Invalid();
                        }
                        if (create)
                        {
                            var asset = new ProjectAsset(edit.Id, AssetKind.Midi, path) { Icon = data.Icon };
                            document = AssetFolders.MoveAsset(document with { Assets = [.. document.Assets, asset] }, edit.Id, folderId);
                        }
                        else
                        {
                            document = document with
                            {
                                Assets = document.Assets.Select(item =>
                                    item.Id == edit.Id ? item with { Icon = data.Icon } : item).ToArray()
                            };
                        }
                        writes.Add(edit.Id, (path, source?.Path, text));
                        descriptions.Add(text);
                        continue;
                    }
                }
                if (resource.Extension == ".nvmat" && JsonSerializer.Deserialize<MaterialAsset>(text)?.Id != edit.Id ||
                    resource.Extension == ".nvstyle" && JsonSerializer.Deserialize<TextStyleAsset>(text)?.Id != edit.Id)
                {
                    throw Invalid();
                }
                descriptions.Add(text);
            }
            else if (source is { IsText: true })
            {
                if (edit.Operation == EditorAssetOperation.Copy)
                {
                    resource = copies.Value.Resource(source, path);
                    children = children.Select(item => copies.Value.Resource(item, $"{path}/{item.Name}")).ToArray();
                }
                else
                {
                    resource = source with { Path = path };
                    children = children.Select(item => item with { Path = $"{path}/{item.Name}" }).ToArray();
                }
                text = resource.Source;
            }
            else if (source is null || edit.Operation is not (EditorAssetOperation.Move or EditorAssetOperation.Copy))
            {
                throw Invalid();
            }
            if (resource.IsText)
            {
                resource = resource with { Source = text! };
                text = SubAssetStorage.Pack(resource, children);
                resource = resource with { Revision = Hash(text) };
            }
            // Keep the original encoding and BOM on moves and copies that need no ID changes.
            if (source is not null && text == previous && edit.Operation is EditorAssetOperation.Move or EditorAssetOperation.Copy)
            {
                text = null;
            }
            writes.Add(resource.Id, (path, source?.Path, text));
            document = document with
            {
                Resources = [.. document.Resources, resource, .. children.Select(item => item with { Revision = Hash(item.Source) })]
            };
        }
        AssetRelations.CheckRemoval(file.Document, document);
        if (writes.Keys.Any(id => document.Resources.Any(item => item.Id == id && item.Extension == ".hlsli")))
        {
            ValidateIncludes(document);
        }
        Summary = string.Join(Environment.NewLine, descriptions);
        proposed = document;
    }

    private void ValidateIncludes(ProjectDocument document)
    {
        var copies = writes.Where(pair => pair.Value.Source is not null &&
                !original.Document.Resources.Any(resource => resource.Id == pair.Key))
            .ToDictionary(pair => original.Document.Resources.Single(item => item.Path == pair.Value.Source).Id, pair => pair.Key);
        var relocated = ShaderIncludes.Relocate(original.Document, document);
        if (copies.Count != 0)
        {
            relocated = ShaderIncludes.Relocate(original.Document, relocated, copies);
        }
        // Move files that require shader rewrites in the project panel. Script proposals cannot implicitly edit other sources.
        if (document.Scripts.Zip(relocated.Scripts).Any(pair => pair.First.Source != pair.Second.Source) ||
            document.Resources.Zip(relocated.Resources).Any(pair => pair.First.Source != pair.Second.Source))
        {
            throw new InvalidDataException(UiLanguage.Get("AssetInUse"));
        }
        foreach (var item in document.Resources.Where(item => item.Extension == ".hlsli" && writes.ContainsKey(item.Id)))
        {
            _ = ShaderIncludes.Expand(document.Resources, item.Path, item.Source);
        }
    }

    public string Summary { get; }

    public (ProjectDocument Document, ImportedFiles Files) Apply()
    {
        var root = original.DirectoryPath;
        if (TimelineFiles.ManifestChanged(original))
        {
            throw Changed(original.Path);
        }
        ProjectWritePlan.CheckRecovery(root, originals.Keys.Concat(writes.Values.Select(item => item.Path))
            .Concat(directories).SelectMany(path => new[] { path, path + ".meta" }));
        foreach (var (path, digest) in originals)
        {
            AssetDisk.CheckPath(root, path);
            if (!File.Exists(path) || Digest(path) != digest)
            {
                throw Changed(path);
            }
        }
        using var transaction = new AssetFileEdit(root, trackMetadata: true);
        foreach (var folder in directories)
        {
            var full = AssetDisk.Resolve(root, folder);
            if (Path.Exists(full) || Path.Exists(full + ".meta"))
            {
                throw Changed(full);
            }
            if (!Directory.Exists(Path.GetDirectoryName(full)))
            {
                throw Changed(full);
            }
            transaction.CreateDirectory(folder);
        }
        var history = new ImportedFiles(original, [], directories.Select(path => AssetDisk.Resolve(root, path)));
        var before = writes.Where(pair => pair.Value.Text is null)
            .ToDictionary(pair => pair.Key, pair => AssetDisk.Resolve(root, pair.Value.Source!));
        // Copy binary input before retiring originals. No script can supply a filesystem source path.
        foreach (var (id, source) in before)
        {
            transaction.CopyFile(source, AssetDisk.Resolve(root, writes[id].Path));
        }
        history.PreserveOriginals(original, removed, transaction, originals);
        foreach (var (path, _, text) in writes.Values)
        {
            if (text is not null)
            {
                transaction.RestoreGenerated(path, text, create: true);
            }
        }
        var document = proposed with
        {
            Assets = proposed.Assets.Select(asset => writes.ContainsKey(asset.Id)
                ? asset with { Fingerprint = Stamp(AssetDisk.Resolve(root, asset.Path)) } : asset).ToArray(),
            Resources = proposed.Resources.Select(resource => !resource.IsText && writes.ContainsKey(resource.Id)
                ? resource with { Revision = Stamp(AssetDisk.Resolve(root, resource.Path)) }
                : resource).ToArray()
        };
        var target = original with { Document = document };
        AssetDatabase.WriteMetadata(target, transaction.RecordMetadata);
        history.RecordCopies(target, writes.Values.Select(item => AssetDisk.Resolve(root, item.Path)), generatedDocuments: true);
        transaction.Commit();
        return (document, history);
    }

    private static string Stamp(string path)
    {
        var file = new FileInfo(path);
        return $"{file.Length}/{file.LastWriteTimeUtc.Ticks}";
    }

    private static string Digest(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static string Hash(string source) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(source)));

    private static InvalidDataException Invalid() => new(UiLanguage.Get("ScriptEditorToolResult"));
    private static IOException Changed(string path) => new(UiLanguage.Format("ProjectFileExternalChanges", Path.GetFileName(path)));
}
