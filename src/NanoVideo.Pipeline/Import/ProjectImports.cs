using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Localization;
using NanoVideo.Scripting;

namespace NanoVideo.Pipeline;

/// <summary>Produces immutable, content-addressed children. Only a complete receipt can replace a previous generation.</summary>
public static class ProjectImports
{
    public const string SCORE_KEY = "score";

    public static async Task<ImportBatch> PrepareAsync(ProjectFile file, ProjectScripts? scripts, bool trusted,
        CancellationToken token, Action<double, int, string>? progress = null, IReadOnlySet<Guid>? force = null,
        Action<ScriptLog>? log = null, bool warmMedia = true)
    {
        var batch = new ImportBatch();
        var extensions = new Dictionary<string, ImporterSchema>(StringComparer.OrdinalIgnoreCase);
        await using var worker = new ScriptWorkerClient();
        if (trusted && scripts is { Success: true, Importers.Count: > 0 })
        {
            worker.SetProject(scripts);
            foreach (var importer in scripts.Importers.Values)
            {
                foreach (var extension in importer.Extensions)
                {
                    extensions.Add(extension, importer);
                }
            }
        }
        var document = file.Document;
        var sources = document.Assets.Where(a => a.Origin is null).ToDictionary(a => a.Id);
        var inputs = sources.Values.Select(a => (a.Id, a.Path, a.ImportProfile))
            .Concat(document.Resources.Where(r => r.Origin is null && !r.Missing && extensions.ContainsKey(r.Extension))
                .Select(r => (r.Id, r.Path, r.ImportProfile))).ToArray();
        var lazyReader = new Lazy<AssetReader>(() => AssetDatabase.Open(file, token: token));
        for (var index = 0; index < inputs.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            var (id, relative, profile) = inputs[index];
            var source = sources.GetValueOrDefault(id);
            var extension = Path.GetExtension(relative).ToLowerInvariant();
            var importer = extensions.GetValueOrDefault(extension);
            var midi = extension is ".mid" or ".midi";
            progress?.Invoke(index, inputs.Length, relative);
            try
            {
                var path = AssetDisk.Resolve(file.DirectoryPath, relative);
                if (!File.Exists(path))
                {
                    continue;
                }
                var stamp = AssetDisk.Stamp(path);
                if (source is not null && warmMedia && !midi && importer is null)
                {
                    await MediaImporter.PrepareAsync(file.DirectoryPath, source, path, token, force?.Contains(id) == true).ConfigureAwait(false);
                }
                if (!midi && importer is null)
                {
                    continue;
                }
                var reader = lazyReader.Value;
                var recipe = Digest(JsonSerializer.SerializeToUtf8Bytes(new
                {
                    Format = 2, id, relative, Hash = reader.GetAssetDependencyHash(id), profile, source?.ImportSettings,
                    importer?.Id, importer?.Version, Build = importer is null ? null : scripts!.CacheKey
                }));
                var receipt = Path.Combine(file.DirectoryPath, "caches", "imported", $"{id:N}", recipe + ".json");
                AssetDisk.CheckPath(file.DirectoryPath, receipt);
                var retain = importer is null && (!trusted || scripts is { Success: false }) &&
                    (document.Assets.Any(a => a.Origin?.ParentId == id && a.Origin.Key != SCORE_KEY) ||
                     document.Resources.Any(r => r.Origin?.ParentId == id));
                if (!retain && force?.Contains(id) != true && Restore(file, id, receipt, recipe, reader, token) is { } cached)
                {
                    batch.Results.Add(id, cached);
                    batch.CacheHits++;
                    continue;
                }
                EventScoreAsset? score = null;
                List<ImportedObject> outputs = [];
                Dictionary<Guid, string> dependencies = [];
                if (midi && source is not null)
                {
                    score = await MediaImporter.ReadScoreAsync(file.DirectoryPath, source, path, token, force?.Contains(id) == true).ConfigureAwait(false);
                    outputs.Add(new(SCORE_KEY, "EventScore", false, DataAssetDocument.From(score, EventScoreAsset.TYPE_ID), null, null));
                }
                if (importer is not null)
                {
                    var bytes = await File.ReadAllBytesAsync(path, token).ConfigureAwait(false);
                    var settings = profile?.Importer == importer.Id ? JsonSerializer.Deserialize<JsonElement>(profile.Settings)
                        : DataAssetFields.Defaults(importer.Fields);
                    var request = new AssetImportRequest(importer.Id, id, relative, bytes, settings) { BuiltInScore = score };
                    var result = await worker.ImportAsync(request, Timeout.InfiniteTimeSpan, true, token, log, reader,
                        (fraction, detail) => progress?.Invoke(index + fraction, inputs.Length,
                            string.IsNullOrEmpty(detail) ? relative : detail)).ConfigureAwait(false);
                    if (!result.Success || result.Import is not { } imported)
                    {
                        throw new InvalidDataException(string.Join("\n", result.Diagnostics.Select(issue => issue.Message)));
                    }
                    foreach (var dependency in imported.Dependencies.Append(importer.ScriptId).Distinct())
                    {
                        dependencies[dependency] = reader.GetAssetDependencyHash(dependency);
                    }
                    outputs.AddRange(imported.Objects);
                }
                if (importer is not null && source is not null && warmMedia && !midi && !outputs.Any(item => item.IsMain))
                {
                    await MediaImporter.PrepareAsync(file.DirectoryPath, source, path, token, force?.Contains(id) == true)
                        .ConfigureAwait(false);
                }
                if (stamp != AssetDisk.Stamp(path))
                {
                    throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", relative));
                }
                var output = await PublishAsync(file, id, outputs, recipe, dependencies, token).ConfigureAwait(false);
                if (retain)
                {
                    // Preserve scripted siblings while project code is unavailable.
                    output = output with
                    {
                        Assets = [.. output.Assets, .. document.Assets.Where(a => a.Origin?.ParentId == id && a.Origin.Key != SCORE_KEY)],
                        Resources = document.Resources.Where(r => r.Origin?.ParentId == id).ToArray()
                    };
                }
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(receipt)!);
                    await WriteAtomicAsync(receipt, JsonSerializer.SerializeToUtf8Bytes(output with
                    {
                        Resources = output.Resources.Select(r => r with { Source = "" }).ToArray()
                    }), token).ConfigureAwait(false);
                }
                batch.Results.Add(id, output);
            }
            catch (Exception ex) when (ex is not OperationCanceledException && ex is not OutOfMemoryException)
            {
                batch.FailedSources.Add(id);
                batch.Failures.Add($"{relative} · {ex.Message}");
            }
        }
        progress?.Invoke(inputs.Length, inputs.Length, "");
        return batch;
    }

    private static async Task<ImportReceipt> PublishAsync(ProjectFile file, Guid id, List<ImportedObject> outputs,
        string recipe, Dictionary<Guid, string> dependencies, CancellationToken token)
    {
        List<ProjectAsset> media = [];
        List<ProjectResource> data = [];
        var ids = new HashSet<Guid>();
        foreach (var output in outputs)
        {
            token.ThrowIfCancellationRequested();
            var origin = new AssetOrigin(id, output.Key, output.Name, output.IsMain)
            {
                Dependencies = [.. dependencies.Keys.Order()]
            };
            var child = origin.StableId();
            if (!ids.Add(child))
            {
                throw new InvalidDataException(LanguageCatalog.Get("ProjectInvalidAssetIndex"));
            }
            var extension = output.Data is not null ? ".nvasset" : output.Extension;
            if (extension is null || extension.Length < 2 || extension[0] != '.' || !extension.Skip(1).All(char.IsAsciiLetterOrDigit) ||
                output.Data is null && extension == ".nvasset")
            {
                throw new InvalidDataException(LanguageCatalog.Format("AssetImportUnsupported", output.Name));
            }
            var bytes = output.Data is not null ? JsonSerializer.SerializeToUtf8Bytes(output.Data)
                : output.Bytes ?? throw new InvalidDataException();
            var hash = Digest(bytes);
            var relative = $"Assets/.nvimport-{child:N}-{hash}{extension}";
            var path = AssetDisk.Resolve(file.DirectoryPath, relative);
            var resource = output.Data is { TypeId: not EventScoreAsset.TYPE_ID };
            var kind = resource ? default : AssetCatalog.CandidateKind(relative);
            if (!File.Exists(path) || !Verify(path, hash, token))
            {
                await WriteAtomicAsync(path, bytes, token).ConfigureAwait(false);
            }
            if (resource)
            {
                data.Add(new(child, relative, Encoding.UTF8.GetString(bytes)) { Origin = origin, Revision = hash });
            }
            else
            {
                var asset = new ProjectAsset(child, kind, relative)
                {
                    Origin = origin, Fingerprint = AssetDisk.Stamp(path), Icon = output.Data?.Icon
                };
                await MediaImporter.PrepareAsync(file.DirectoryPath, asset, path, token).ConfigureAwait(false);
                media.Add(asset);
            }
        }
        return new(recipe, dependencies, [.. media], [.. data]);
    }

    private static ImportReceipt? Restore(ProjectFile file, Guid parent, string path, string recipe, AssetReader reader,
        CancellationToken token)
    {
        if (!File.Exists(path))
        {
            return null;
        }
        try
        {
            var result = JsonSerializer.Deserialize<ImportReceipt>(File.ReadAllBytes(path));
            if (result is not { Dependencies: not null, Assets: not null, Resources: not null } || result.Recipe != recipe ||
                result.Dependencies.Any(d => reader.GetAssetInfo(d.Key) is not { Missing: false } ||
                    reader.GetAssetDependencyHash(d.Key) != d.Value))
            {
                return null;
            }
            var seen = new HashSet<Guid>();
            foreach (var (id, relative, origin) in result.Assets.Select(a => (a.Id, a.Path, a.Origin))
                .Concat(result.Resources.Select(r => (r.Id, r.Path, r.Origin))))
            {
                var prefix = $"Assets/.nvimport-{id:N}-";
                if (origin?.ParentId != parent || origin.StableId() != id || !seen.Add(id) ||
                    !relative.StartsWith(prefix, StringComparison.Ordinal) || relative.Length <= prefix.Length + 64 ||
                    !Verify(AssetDisk.Resolve(file.DirectoryPath, relative), relative.Substring(prefix.Length, 64), token))
                {
                    return null;
                }
            }
            return result with
            {
                Resources = result.Resources.Select(r => r with
                {
                    Source = File.ReadAllText(AssetDisk.Resolve(file.DirectoryPath, r.Path))
                }).ToArray()
            };
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or ArgumentException)
        {
            return null;
        }
    }

    private static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    private static bool Verify(string path, string hash, CancellationToken token)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashDataAsync(stream, token).AsTask().GetAwaiter().GetResult()) == hash;
    }

    private static async Task WriteAtomicAsync(string path, byte[] bytes, CancellationToken token)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
