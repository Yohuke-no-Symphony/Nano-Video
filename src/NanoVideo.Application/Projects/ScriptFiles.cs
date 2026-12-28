using System.Security.Cryptography;
using System.Text;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class ScriptFiles
{
    private const string ROOT = "Assets/Scripts";
    private static readonly UTF8Encoding utf8 = new(false, true);

    // 历史快照里的摘要属于旧版本。重用已知的同步基线，避免把磁盘上的未知修改当成可覆盖版本。
    public static ProjectDocument ForRestore(ProjectDocument current, ProjectDocument target)
    {
        var known = current.Scripts.ToDictionary(s => s.Id);
        var scripts = target.Scripts.Select(item =>
            known.TryGetValue(item.Id, out var now) && now.Path == item.Path
                ? item with { SourceHash = now.SourceHash } : item with { SourceHash = null }).ToArray();
        return target.Scripts.SequenceEqual(scripts) ? target : target with { Scripts = scripts };
    }

    /// <summary>保存工程内的全部脚本，校验每个源文件的磁盘版本。</summary>
    public static ProjectFile Save(ProjectFile file) => Save(file, static _ => true);

    internal static ProjectFile Save(ProjectFile file, ProjectUpgrade? upgrade) => Save(file, static _ => true, upgrade);

    /// <summary>只写入新脚本和当前编辑的文件，其他文件的外部改动留给下一次刷新。</summary>
    public static ProjectFile SaveEdits(ProjectFile file, Guid? editedId = null) =>
        Save(file, script => script.Path is null || script.Id == editedId);

    private static ProjectFile Save(ProjectFile file, Func<ScriptAsset, bool> shouldWrite, ProjectUpgrade? upgrade = null)
    {
        var document = ScriptAssets.Normalize(file.Document);
        var scripts = document.Scripts.ToArray();
        var sources = ScriptClassSource.UpgradeForProject(scripts);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var writes = new List<(string Relative, string Source, string? Previous)>();
        for (var i = 0; i < scripts.Length; i++)
        {
            var script = scripts[i];
            var source = sources[i];
            var extension = Extension(script);
            var name = string.Concat(script.Label.Select(c => char.IsControl(c) || "/\\:*?\"<>|".Contains(c) ? '_' : c)).Trim(' ', '.');
            var directory = AssetFolders.RelativePath(document, AssetFolders.FolderOf(document, script));
            var relative = script.Path ?? $"{directory}/{name}{extension}";
            var path = Resolve(file, relative);
            if (!relative.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(LanguageCatalog.Format("ScriptFileExtensionMismatch", relative));
            }
            for (var n = 2; script.Path is null && (used.Contains(relative) ||
                File.Exists(path) && File.ReadAllText(path, utf8) != source); n++)
            {
                relative = $"{directory}/{name} {n}{extension}";
                path = Resolve(file, relative);
            }
            if (!used.Add(relative))
            {
                throw new InvalidDataException(LanguageCatalog.Format("ScriptFileDuplicatePath", relative));
            }
            if (script.Missing || !shouldWrite(script))
            {
                continue;
            }
            var actual = File.Exists(path) ? Hash(File.ReadAllText(path, utf8)) : null;
            var expected = Hash(source);
            if (expected != actual)
            {
                if (actual is null && script.SourceHash is not null && File.Exists(file.Path))
                {
                    throw new IOException(LanguageCatalog.Format("ScriptFileMoved", script.Label));
                }
                if (actual is not null && actual != script.SourceHash)
                {
                    throw new IOException(LanguageCatalog.Format("ScriptFileExternalChanges", script.Label));
                }
                writes.Add((relative, source, actual));
            }
            scripts[i] = script with { Source = source, Path = relative, SourceHash = expected };
        }
        foreach (var (relative, source, previous) in writes)
        {
            if (upgrade is null)
            {
                Write(file, relative, source, previous);
            }
            else
            {
                upgrade.Replace(Resolve(file, relative), () => Write(file, relative, source, previous));
            }
        }
        return Replace(file, document, scripts);
    }

    public static ProjectFile Load(ProjectFile file)
    {
        var scripts = file.Document.Scripts.Select(script =>
        {
            if (script.Path is not { } relative)
            {
                return script;
            }
            var path = Resolve(file, relative);
            if (!relative.EndsWith(Extension(script), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(LanguageCatalog.Format("ScriptFileExtensionMismatch", relative));
            }
            if (!File.Exists(path))
            {
                return script with { Missing = true };
            }
            var source = File.ReadAllText(path, utf8);
            return script with { Source = source, SourceHash = Hash(source), Missing = false };
        }).ToArray();
        return Replace(file, file.Document, scripts);
    }

    public static ProjectFile Refresh(ProjectFile file)
    {
        var root = Resolve(file, ROOT + "/");
        var current = file.Document;
        var paths = Directory.Exists(root) ? Directory.EnumerateFiles(root, "*", new EnumerationOptions
        {
            RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false
        }).Where(path => Path.GetExtension(path).ToLowerInvariant() is ".cs" or ".sksl")
            .Select(path => Path.GetRelativePath(file.DirectoryPath, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal).ToArray() : [];
        var indexed = current.Scripts.Where(s => s.Path is not null).ToDictionary(s => s.Path!);
        var missing = indexed.Values.Where(s => !paths.Contains(s.Path)).ToArray();
        var scripts = current.Scripts.ToDictionary(s => s.Id);
        foreach (var item in missing)
        {
            scripts[item.Id] = item with { Missing = true };
        }
        foreach (var relative in paths)
        {
            var source = File.ReadAllText(Resolve(file, relative), utf8);
            var hash = Hash(source);
            var shader = relative.EndsWith(".sksl", StringComparison.OrdinalIgnoreCase);
            var label = Path.GetFileNameWithoutExtension(relative);
            var original = indexed.GetValueOrDefault(relative);
            if (original is null)
            {
                var matches = missing.Where(s => s.SourceHash == hash && scripts[s.Id].Missing &&
                    shader == (s.Kind == "Shader")).ToArray();
                original = matches.Length == 1 ? matches[0] : null;
            }
            if (original is { Missing: false, SourceHash: not null } && Hash(original.Source) != original.SourceHash &&
                hash != original.SourceHash && source != original.Source)
            {
                throw new IOException(LanguageCatalog.Format("ScriptFileConflict", label));
            }
            var asset = original ?? new(Guid.NewGuid(), shader ? "Shader" : "Code", label, source, []);
            if (original is not null && original.SourceHash == hash && !original.Missing && original.Path == relative)
            {
                continue;
            }
            asset = asset with { Label = label, Source = source, Path = relative, SourceHash = hash, Missing = false };
            scripts[asset.Id] = asset;
            var folderId = AssetFolders.ScriptRoot;
            foreach (var part in relative[(ROOT.Length + 1)..].Split('/')[..^1])
            {
                var found = current.Folders.FirstOrDefault(f => f.ParentId == folderId && f.Name == part);
                if (found is null)
                {
                    found = new(Guid.NewGuid(), folderId, part);
                    current = current with { Folders = [.. current.Folders, found] };
                }
                folderId = found.Id;
            }
            var map = current.ScriptFolderIds;
            current = current with { ScriptFolderIds = folderId == AssetFolders.ScriptRoot
                ? map.Remove(asset.Id) : map.SetItem(asset.Id, folderId) };
        }
        return Replace(file, current, scripts.Values.ToArray());
    }

    public static string Resolve(ProjectFile file, string relative)
    {
        if (!relative.StartsWith(ROOT + "/", StringComparison.Ordinal) || relative.Contains('\\') ||
            relative.Split('/').Any(part => part is "." or ".." || part.Contains(':')))
        {
            throw new InvalidDataException(LanguageCatalog.Format("ScriptFileOutsideRoot", ROOT, relative));
        }
        var path = Path.GetFullPath(file.DirectoryPath);
        foreach (var part in relative.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            path = Path.Combine(path, part);
            var info = new FileInfo(path);
            if (info.LinkTarget is not null || info.Attributes != (FileAttributes)(-1) &&
                info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException(LanguageCatalog.Format("ScriptFileSymlink", relative));
            }
        }
        return path;
    }

    private static ProjectFile Replace(ProjectFile file, ProjectDocument doc, ScriptAsset[] scripts)
    {
        if (doc.Scripts.SequenceEqual(scripts))
        {
            return file with { Document = doc };
        }
        return file with { Document = ScriptAssets.Normalize(doc with { Scripts = scripts }) };
    }

    private static void Write(ProjectFile file, string relative, string source, string? previous)
    {
        var path = Resolve(file, relative);
        var parent = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(parent);
        var temp = Path.Combine(parent, $".{Guid.NewGuid():N}.tmp");
        using var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            stream.Write(utf8.GetBytes(source));
            stream.Flush(true);
            stream.Close();
            path = Resolve(file, relative);
            if ((File.Exists(path) ? Hash(File.ReadAllText(path, utf8)) : null) != previous)
            {
                throw new IOException(LanguageCatalog.Format("ScriptFileChangedBeforeWrite", relative));
            }
            File.Move(temp, path, previous is not null);
        }
        finally
        {
            stream.Close();
            File.Delete(temp);
        }
    }

    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(utf8.GetBytes(value)));
    private static string Extension(ScriptAsset script) => script.Kind == "Shader" ? ".sksl" : ".cs";
}
