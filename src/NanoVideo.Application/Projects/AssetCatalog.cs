using NanoVideo.Core.Assets;
using System.Text.Json;
using NanoVideo.Core.Graph;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class AssetCatalog
{
    public static IEnumerable<string> BindingIssues(ProjectDocument document, bool includeUnassigned = false,
        Func<VisualNode, string>? nodeTitle = null, Func<Guid, VisualNode[]>? compiledNodes = null)
    {
        var assets = document.Assets.ToDictionary(a => a.Id);
        var tracks = document.Sequence.Tracks.Where(t => t.Kind == TrackKind.Standard).Select(t => t.Id).ToHashSet();
        var clips = document.Sequence.Tracks.SelectMany(t => t.Clips).ToDictionary(c => c.Id);
        var ids = ProjectReferences.LocalSources(document.Sequence).Concat(assets.Keys).ToHashSet();
        var mediaInputs = new HashSet<(Guid Instance, Guid Node)>();
        foreach (var (instance, node) in ProjectReferences.Inputs(document, includeUnassigned, compiledNodes))
        {
            if (SourceResolver.InputKind(node) is not { } kind)
            {
                continue;
            }
            if (instance is not null)
            {
                mediaInputs.Add((instance.Id, node.Id));
            }
            var sources = SourceResolver.Resolve(instance, node);
            var label = nodeTitle?.Invoke(node) ?? node.Label;
            if (sources.Length == 0)
            {
                if (includeUnassigned && !(kind == AssetKind.Image && node.Kind is "GraphInput" or "EffectInput"))
                {
                    yield return LanguageCatalog.Format("AssetBindingMissing", label);
                }
                continue;
            }
            foreach (var id in sources)
            {
                if (!ids.Contains(id))
                {
                    yield return LanguageCatalog.Format("AssetBindingRemoved", label);
                }
                else if (!tracks.Contains(id) &&
                    !(clips.TryGetValue(id, out var clip) && SourceCompatibility.Accepts(kind, clip)) &&
                    !(assets.TryGetValue(id, out var asset) && SourceCompatibility.Accepts(kind, asset.Kind)))
                {
                    yield return label + " · " + LanguageCatalog.Get("SequenceInvalidInputSource");
                }
            }
        }
        foreach (var clip in clips.Values)
        {
            if (clip.AssetId is { } id && !assets.ContainsKey(id))
            {
                yield return LanguageCatalog.Format("AssetClipRemoved", clip.Name);
            }
            if (clip.Rig is { } rig && (includeUnassigned || !clip.ContentDisabled))
            {
                foreach (var invalid in InvalidRigSources(document.Sequence, rig))
                {
                    yield return LanguageCatalog.Format("Rig.Invalid", $"{clip.Name} · {invalid}");
                }
            }
        }
        foreach (var effect in ProjectReferences.Effects(document.Sequence).Where(e => includeUnassigned || e.Enabled))
        {
            foreach (var key in effect.Bindings.Keys)
            {
                // For non-media bindings such as markers and visual focus, check only that the timeline still contains the target.
                if (Guid.TryParse(key, out var nodeId) &&
                    (mediaInputs.Contains((effect.Id, nodeId)) ||
                     compiledNodes is not null && effect.UsesGraph && compiledNodes(effect.GraphId).All(n => n.Id != nodeId)))
                {
                    continue;
                }
                if (effect.Sources(key).Any(source => !ids.Contains(source)))
                {
                    yield return LanguageCatalog.Format("AssetSourceRemoved", key);
                }
            }
        }
    }

    internal static IEnumerable<string> InvalidRigSources(TimelineSequence sequence, RigInstance rig) =>
        rig.Parameters is null ? [nameof(RigInstance.Parameters)] : rig.Parameters.Where(binding => binding is null || binding.Source switch
        {
            RigParameterSource.Blackboard => !sequence.Blackboard.Variables.Any(v => v.Id == binding.SourceId &&
                v.Kind is BlackboardKind.Boolean or BlackboardKind.Number or BlackboardKind.Enum),
            RigParameterSource.Component => !ProjectReferences.Components(sequence).Any(c => c.Id == binding.SourceId),
            _ => false
        }).Select(b => b is null ? nameof(RigInstance.Parameters) : $"{b.ParameterId} · {b.SourceId}");

    public static AssetKind Classify(string path)
    {
        var kind = CandidateKind(path);
        if (!Path.GetExtension(path).Equals(".nvasset", StringComparison.OrdinalIgnoreCase))
        {
            return kind;
        }
        if (DataAssetDocument.Parse(File.ReadAllText(path))?.TypeId == EventScoreAsset.TYPE_ID)
        {
            return AssetKind.Midi;
        }
        throw new NotSupportedException(LanguageCatalog.Format("AssetImportUnsupported", Path.GetFileName(path)));
    }

    /// <summary>Drag previews infer possible types. Import and relink operations inspect the file contents.</summary>
    public static AssetKind CandidateKind(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mid" or ".midi" or ".nvasset" => AssetKind.Midi,
        ".png" or ".jpg" or ".jpeg" or ".webp" or ".bmp" => AssetKind.Image,
        ".mp4" or ".mov" or ".m4v" or ".mkv" or ".webm" or ".avi" or ".ts" or ".m2ts" or ".mpg" or ".mpeg" => AssetKind.Video,
        ".wav" or ".flac" or ".mp3" or ".m4a" or ".aac" or ".ogg" or ".aiff" or ".opus" => AssetKind.Audio,
        _ => throw new NotSupportedException(LanguageCatalog.Format("AssetImportUnsupported", Path.GetFileName(path)))
    };

    /// <summary>Keep authoring and copying on original bytes. A same-kind main import can replace the playback stream.</summary>
    public static string ResolvePlayback(ProjectFile file, ProjectAsset asset)
    {
        var output = asset.Origin is null
            ? file.Document.Assets.FirstOrDefault(item => item.Origin is { Main: true } origin &&
                origin.ParentId == asset.Id && asset.Kind == item.Kind) : null;
        return Resolve(file, output ?? asset);
    }

    public static string Resolve(ProjectFile file, ProjectAsset asset) =>
        AssetDisk.Resolve(file.DirectoryPath, asset.Path);

    /// <summary>Resolves a font from the active project or its frozen copy. An explicit broken link must stay broken.</summary>
    public static string? ResolveFont(ProjectDocument document, string? directory, Guid? id)
    {
        if (!id.HasValue)
        {
            return DefaultFonts.PathFor(DefaultFonts.SansId);
        }
        var font = document.Resources.FirstOrDefault(item => item.Id == id);
        if (font is null)
        {
            return DefaultFonts.PathFor(id.Value);
        }
        if (font.Missing || !font.IsFont)
        {
            return null;
        }
        return font.FrozenPath ?? (directory is null ? null : AssetDisk.Resolve(directory, font.Path));
    }

    public static bool IsProjectPath(ProjectFile file, string path)
    {
        var relative = Path.GetRelativePath(Path.Combine(file.DirectoryPath, "Assets"), path);
        return !Path.IsPathRooted(relative) && relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar);
    }

    public static ProjectFile Import(ProjectFile file, string source, Guid? preferredFolder = null) =>
        Import(file, source, out _, preferredFolder, default);

    public static ProjectFile Import(ProjectFile file, string source, out ProjectAsset imported,
        Guid? preferredFolder, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        source = Path.GetFullPath(source);
        var kind = CandidateKind(source);
        if (IsProjectPath(file, source))
        {
            // Keep files copied into the project by Finder in place and validate their .meta files in the same scan.
            var relative = AssetDisk.Relative(file, source);
            _ = AssetDisk.Resolve(file.DirectoryPath, relative);
            _ = Classify(source);
            var registered = AssetDatabase.Refresh(file, reloadDocuments: false);
            imported = registered.Document.Assets.FirstOrDefault(asset =>
                asset.Path.Equals(relative, StringComparison.OrdinalIgnoreCase))
                ?? throw AssetMetadata.Invalid(relative);
            return registered;
        }
        var asset = new ProjectAsset(Guid.NewGuid(), kind, source) { ImportSettings = file.Document.Defaults.For(kind) };
        var document = file.Document;
        var root = AssetFolders.Root;
        var folderId = preferredFolder is { } id && AssetFolders.RootOf(document, id) == root ? id : root;
        imported = Bind(file.DirectoryPath, asset, source, AssetFolders.RelativePath(document, folderId), token);
        document = document with { Assets = [.. document.Assets, imported] };
        return file with { Document = folderId == root ? document : AssetFolders.MoveAsset(document, imported.Id, folderId) };
    }

    public static ProjectAsset Bind(string directory, ProjectAsset asset, string source, string? folder = null,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!File.Exists(source))
        {
            throw new FileNotFoundException(LanguageCatalog.Format("AssetRelinkMissing", source), source);
        }
        if (asset.Kind != Classify(source))
        {
            throw new InvalidDataException(LanguageCatalog.Get("AssetRelinkTypeMismatch"));
        }
        var parent = folder ?? "Assets";
        var relative = AssetDisk.AvailablePath(directory, parent, Path.GetFileName(source));
        var destination = AssetDisk.Resolve(directory, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        AssetCopy.Create(source, destination, token);
        try
        {
            var fingerprint = AssetDisk.Stamp(destination);
            AssetMetadata.Ensure(directory, destination, asset.Id, "Media",
                settings: new(asset.Id, "Media") { ImportSettings = asset.ImportSettings, ImportProfile = asset.ImportProfile });
            return asset with
            {
                Path = relative, Fingerprint = fingerprint,
                Icon = relative.EndsWith(".nvasset", StringComparison.OrdinalIgnoreCase)
                    ? DataAssetDocument.Parse(File.ReadAllText(destination))?.Icon : null
            };
        }
        catch
        {
            File.Delete(destination);
            throw;
        }
    }

    public static void VerifyBinding(ProjectFile file, ProjectAsset asset)
    {
        var path = Resolve(file, asset);
        AssetMetadata.Check(file.DirectoryPath, path, asset.Id, "Media");
        if (File.Exists(path) && asset.Fingerprint is { } stamp && AssetDisk.Stamp(path) != stamp)
        {
            throw new IOException(LanguageCatalog.Format("ProjectFileExternalChanges", asset.Name));
        }
    }
}
