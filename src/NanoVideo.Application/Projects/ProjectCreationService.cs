using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class ProjectCreationService
{
    public static string Target(string parent, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parent);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 || name.EndsWith('.') || name != name.Trim())
        {
            throw new ArgumentException(LanguageCatalog.Get("ProjectInvalidNameCharacters"));
        }

        return Path.Combine(Path.GetFullPath(parent), name, name + ".nvproj");
    }

    public static ProjectFile Create(string parent, ProjectDocument document, ProjectFile? original = null,
        string? masterAudio = null, bool linkAudio = false, double? masterDuration = null)
    {
        document = AssetFolders.Prune(document);
        var path = Target(parent, document.Name);
        var directory = Path.GetDirectoryName(path)!;
        if (Path.Exists(directory))
        {
            throw new IOException(LanguageCatalog.Get("ProjectDestinationExists"));
        }

        Directory.CreateDirectory(parent);
        var stage = Path.Combine(Path.GetFullPath(parent), $".nvproj-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(Path.Combine(stage, "backup"));
            if (original is not null)
            {
                AssetDatabase.CopyBinaryResources(original, stage, document.Resources);
            }
            if (original is not null || masterAudio is not null)
            {
                // 模板节点可能直接引用主轨 ID。替换音频时沿用该 ID，保留其他分析轨的绑定。
                ProjectAsset? master = null;
                if (masterAudio is not null)
                {
                    var id = document.MasterId ?? Guid.NewGuid();
                    master = AssetCatalog.Bind(stage, new(id, AssetKind.Audio, masterAudio, linkAudio),
                        masterAudio, linkAudio);
                }
                var copied = document.Assets.Select(asset => asset.Id == master?.Id ? master :
                    asset.Linked || original is null ? asset :
                    AssetCatalog.Bind(stage, asset, AssetCatalog.Resolve(original, asset), false,
                        AssetFolders.RelativePath(document, AssetFolders.FolderOf(document, asset)))).ToList();
                if (master is not null && document.MasterId is null)
                {
                    copied.Add(master);
                }
                document = document with { Assets = copied.ToArray(), MasterId = master?.Id ?? document.MasterId };
                if (master is not null && masterDuration is { } duration &&
                    !document.Sequence.Tracks.Any(t => t.Clips.Any(clip => clip.AssetId == master.Id)))
                {
                    if (!double.IsFinite(duration) || duration <= 0)
                    {
                        throw new InvalidDataException(LanguageCatalog.Get("ProjectMasterDurationInvalid"));
                    }
                    var clip = new Clip(Guid.NewGuid(), master.Name, ClipKind.Audio, 0, duration)
                    {
                        AssetId = master.Id, SourceDuration = duration
                    };
                    var track = new Track(Guid.NewGuid(), master.Name, TrackKind.Standard) { Clips = [clip] };
                    document = document with
                    {
                        Sequence = document.Sequence with { Tracks = [.. document.Sequence.Tracks, track] }
                    };
                }
            }
            var temporary = Path.Combine(stage, Path.GetFileName(path));
            document = ProjectStore.Persist(new(temporary, document)).Document;
            if (original is not null)
            {
                new ProjectVersions(original).CopyRetained(new(temporary, document), includeOutputs: true);
            }
            _ = ProjectStore.Open(temporary);
            Directory.Move(stage, directory);
            return new(path, document);
        }
        finally
        {
            if (Directory.Exists(stage))
            {
                Directory.Delete(stage, true);
            }
        }
    }
}
