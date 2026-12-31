using System.IO.Compression;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Library;

public sealed partial class AssetPackage
{
    internal ProjectWritePlan Prepare(AssetImportReview review, IReadOnlyDictionary<Guid, AssetImportAction> choices,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (review.MissingDependencies(choices) is { Length: > 0 } missing)
        {
            var names = Manifest.Files.ToDictionary(file => file.Id, file => file.Path);
            foreach (var item in Manifest.External)
            {
                names.Add(item.Id, item.Path);
            }
            throw Missing(string.Join(", ", missing.Select(id => names[id])));
        }
        using var input = File.OpenRead(archivePath);
        if (Copy(input, Stream.Null, token) != archiveDigest)
        {
            throw Invalid(Path.GetFileName(archivePath));
        }
        input.Position = 0;
        using var archive = new ZipArchive(input, ZipArchiveMode.Read);
        var destinations = review.TargetPaths(choices);
        var selected = Manifest.Files.Where(item => choices.GetValueOrDefault(item.Id, AssetImportAction.Skip)
            is AssetImportAction.Import or AssetImportAction.Copy or AssetImportAction.Update).ToArray();
        var ids = Manifest.Files.ToDictionary(item => item.Id,
            item => choices.GetValueOrDefault(item.Id) == AssetImportAction.Copy ? Guid.NewGuid() : item.Id);
        foreach (var reference in Manifest.External)
        {
            ids.Add(reference.Id, review.Replacements.GetValueOrDefault(reference.Id, reference.Id));
        }
        foreach (var item in selected)
        {
            if ((item.Media?.Origin ?? item.Origin) is { } origin && ids.TryGetValue(origin.ParentId, out var parent)
                && parent != origin.ParentId)
            {
                ids[item.Id] = (origin with { ParentId = parent }).StableId();
            }
        }
        var written = selected.ToDictionary(item => item.Id, item => ids[item.Id]);
        var byDestination = selected.ToDictionary(item => ids[item.Id]);
        var mapped = new AssetPackageMap(ids, package.Timelines);
        var timelines = package.Timelines.Where(item => written.ContainsKey(item.Id)).ToArray();
        return ProjectWritePlan.PreparePackage(review, written, CreateDocument, CopyPayload, token);

        void CopyPayload(Guid id, Stream output)
        {
            var file = byDestination[id];
            // Event scores travel through the binary media stage but store the icon in their JSON document too.
            if (file.Media is { Kind: AssetKind.Midi, Icon: { } icon } &&
                file.Path.EndsWith(".nvasset", StringComparison.OrdinalIgnoreCase) &&
                ProjectSelectionCopy.RemapIcon(icon, mapped.Id) != icon)
            {
                using var buffer = new MemoryStream();
                Read(archive, file, buffer, token);
                var source = ScriptFiles.utf8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
                output.Write(ScriptFiles.utf8.GetBytes(DataReferences.Rewrite(source, mapped.Id)));
                return;
            }
            Read(archive, file, output, token);
        }

        ProjectDocument CreateDocument(ProjectWritePlan plan)
        {
            new ProjectVersions(review.Target).ImportBases(archive, timelines, mapped, plan, token);
            var target = TimelineFiles.Capture(review.Target.Document);
            var paths = Manifest.Files.ToDictionary(item => item.Path, item => destinations[item.Id],
                StringComparer.OrdinalIgnoreCase);
            var existing = AssetDatabase.DescribeAssets(target).ToDictionary(item => item.Id);
            foreach (var external in Manifest.External)
            {
                if (existing.GetValueOrDefault(ids[external.Id])?.Path is { } path)
                {
                    paths.Add(external.Path, path);
                }
            }
            var folders = package.Folders.Where(item => written.ContainsKey(item.Id)).Select(item =>
                new AssetFolder(ids[item.Id], item.ParentId is { } parent && parent != AssetFolders.Root
                        ? mapped.Id(parent) : AssetDisk.Folder(target, destinations[item.Id]),
                    Path.GetFileName(destinations[item.Id]))).ToArray();
            var media = package.Assets.Where(item => written.ContainsKey(item.Id)).Select(item => item with
            {
                Id = ids[item.Id], Path = destinations[item.Id], Fingerprint = null,
                Icon = ProjectSelectionCopy.RemapIcon(item.Icon, mapped.Id),
                ImportProfile = ProjectSelectionCopy.RemapProfile(item.ImportProfile, mapped.Id),
                Origin = AssetDisk.IsImportOutput(destinations[item.Id]) ? item.Origin?.Remap(mapped.Id) : null
            }).ToArray();
            var copies = new ProjectSelectionCopy(package, ids);
            var graphs = package.Graphs.Where(item => written.ContainsKey(item.Id)).Select(item =>
            {
                var path = destinations[item.Id];
                var graph = copies.Graph(item, Path.GetFileNameWithoutExtension(path), path);
                if (graph.Definition is not { } definition)
                {
                    return graph;
                }
                // External graph files have no nodes in this package. Keep their public port keys
                // while switching nested instances to the explicitly chosen replacement.
                return graph with
                {
                    Definition = definition with
                    {
                        Effects = definition.Effects.Select(effect =>
                            review.Replacements.TryGetValue(effect.GraphId, out var id) ? effect with { GraphId = id } : effect).ToArray()
                    }
                };
            });
            var resources = package.Resources.Where(item => written.ContainsKey(item.Id)).Select(item => item with
            {
                Id = ids[item.Id], Path = destinations[item.Id], Source = mapped.HasCopies ? copies.ResourceSource(item) : item.Source,
                Origin = AssetDisk.IsImportOutput(destinations[item.Id]) ? item.Origin?.Remap(mapped.Id) : null,
                ImportProfile = ProjectSelectionCopy.RemapProfile(item.ImportProfile, mapped.Id),
                Revision = target.Resources.FirstOrDefault(previous => previous.Id == ids[item.Id])?.Revision
            });
            var scripts = ImportScripts(target, written, ids, paths, token);
            var next = target with
            {
                Folders = [.. target.Folders, .. folders],
                Timelines = Merge(target.Timelines, timelines.Select(t => mapped.Timeline(t, destinations[t.Id])), t => t.Id),
                Graphs = Merge(target.Graphs, graphs, g => g.Id),
                Assets = Merge(target.Assets, media, a => a.Id),
                Resources = Merge(target.Resources, resources, r => r.Id),
                Scripts = Merge(target.Scripts, scripts, s => s.Id)
            };
            var subclips = package.Subclips.Where(item => written.ContainsKey(item.Selection.AssetId)).Select(item =>
            {
                var assetId = mapped.Id(item.Selection.AssetId);
                var duplicate = assetId != item.Selection.AssetId ||
                    target.Subclips.Any(old => old.Id == item.Id && old.Selection.AssetId != assetId);
                return item with
                {
                    Id = duplicate ? Guid.NewGuid() : item.Id, Selection = item.Selection with { AssetId = assetId }
                };
            });
            next = next with
            {
                AssetFolderIds = next.AssetFolderIds.SetItems(media.Select(item =>
                    KeyValuePair.Create(item.Id, AssetDisk.Folder(next, item.Path)))),
                Subclips = Merge(next.Subclips, subclips, item => item.Id)
            };
            var headers = Manifest.External.Where(item => item.Kind == nameof(AssetType.ShaderInclude) ||
                    item.Path.EndsWith(".axaml", StringComparison.OrdinalIgnoreCase))
                .Select(item => new ProjectResource(mapped.Id(item.Id), item.Path));
            var origin = package with { Resources = [.. package.Resources, .. headers] };
            var relocated = ShaderIncludes.Relocate(origin, next, written);
            next = next with
            {
                Scripts = relocated.Scripts.Select((item, index) => byDestination.ContainsKey(item.Id) ? item : next.Scripts[index]).ToArray(),
                Resources = relocated.Resources.Select((item, index) => byDestination.ContainsKey(item.Id) ? item : next.Resources[index]).ToArray()
            };
            next = ScriptAssets.Normalize(TimelineFiles.Activate(next, target.TimelineId));
            var assemblies = new Lazy<ScriptAssemblyGroup[]>(() => ScriptAssemblyPlan.Create(next.Scripts, next.Resources));
            var installed = AssetDatabase.DescribeAssets(next).ToDictionary(item => item.Id);
            foreach (var id in byDestination.Keys)
            {
                token.ThrowIfCancellationRequested();
                foreach (var dependency in Dependencies(next, installed[id], assemblies, token))
                {
                    if (dependency != Guid.Empty && !installed.ContainsKey(dependency) &&
                        NanoVideo.Graph.GraphPresets.Find(dependency) is null)
                    {
                        throw Missing($"{installed[id].Path} ({dependency})");
                    }
                }
            }
            return next;
        }
    }

    private ScriptAsset[] ImportScripts(ProjectDocument target, Dictionary<Guid, Guid> written,
        Dictionary<Guid, Guid> ids, Dictionary<string, string> paths, CancellationToken token)
    {
        var scripts = package.Scripts.Where(item => written.ContainsKey(item.Id)).ToArray();
        var code = scripts.Where(item => item.Kind != "Shader").ToArray();
        if (scripts.Length == 0)
        {
            return [];
        }
        var isolate = code.Any(item => item.Id != ids[item.Id] || item.TypeName is not null &&
            target.Scripts.Any(other => other.Id != item.Id && other.TypeName == item.TypeName));
        var scope = isolate ? $"Copy{Guid.NewGuid():N}" : null;
        var rewritten = code.Length == 0 ? new Dictionary<Guid, string>() : VersionDrawResources.Remap(code, code.Select(item => item.Id).ToHashSet(),
            ids, scope, true, token, paths);
        return scripts.Select(item =>
        {
            var script = item with { Source = rewritten.GetValueOrDefault(item.Id, item.Source) };
            if (scope is not null)
            {
                script = ScriptCopy.Isolate(script, scope);
            }
            var imported = script with
            {
                Id = ids[item.Id], Path = paths[item.Path!],
                SourceHash = target.Scripts.FirstOrDefault(previous => previous.Id == ids[item.Id])?.SourceHash
            };
            if (item.IsEditorOnly && !imported.IsEditorOnly)
            {
                throw Conflict(imported.Path!);
            }
            return imported;
        }).ToArray();
    }

    private static T[] Merge<T>(T[] current, IEnumerable<T> additions, Func<T, Guid> id)
    {
        var incoming = additions.ToDictionary(id);
        var result = new List<T>(current.Length + incoming.Count);
        foreach (var item in current)
        {
            result.Add(incoming.Remove(id(item), out var replacement) ? replacement : item);
        }
        result.AddRange(incoming.Values);
        return result.ToArray();
    }
}
