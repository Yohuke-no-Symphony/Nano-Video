using VisualMusic.Core.Projects;

namespace VisualMusic.Application.Projects;

public static class ProjectCreationService
{
    public static string Target(string parent, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(parent);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (name is "." or ".." || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            name.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 || name.EndsWith('.') || name != name.Trim())
        {
            throw new ArgumentException("工程名称含有无效字符。");
        }

        return Path.Combine(Path.GetFullPath(parent), name, name + ".vmusic");
    }

    public static ProjectFile Create(string parent, ProjectDocument document, ProjectFile? original = null,
        string? masterAudio = null, bool linkAudio = true, double? masterDuration = null)
    {
        document = AssetFolders.Prune(document);
        var path = Target(parent, document.Name);
        var directory = Path.GetDirectoryName(path)!;
        if (Path.Exists(directory))
        {
            throw new IOException("目标已存在，请修改名称或父目录。");
        }

        Directory.CreateDirectory(parent);
        var stage = Path.Combine(Path.GetFullPath(parent), $".vmusic-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(Path.Combine(stage, "backup"));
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
                    AssetCatalog.Bind(stage, asset, AssetCatalog.Resolve(original, asset), false)).ToList();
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
                        throw new InvalidDataException("所选主音轨没有可用时长。");
                    }
                    var clip = new Clip(Guid.NewGuid(), master.Name, ClipKind.Audio, 0, duration)
                    {
                        AssetId = master.Id, SourceDuration = duration
                    };
                    var track = new Track(Guid.NewGuid(), master.Name, TrackKind.Audio) { Clips = [clip] };
                    document = document with
                    {
                        Sequence = document.Sequence with { Tracks = [.. document.Sequence.Tracks, track] }
                    };
                }
            }
            var temporary = Path.Combine(stage, Path.GetFileName(path));
            document = ProjectStore.Persist(new(temporary, document)).Document;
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
