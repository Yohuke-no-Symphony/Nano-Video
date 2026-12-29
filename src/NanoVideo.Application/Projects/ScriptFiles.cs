using System.Security.Cryptography;
using System.Text;
using NanoVideo.Localization;
using NanoVideo.Core.Projects;

namespace NanoVideo.Application.Projects;

public static class ScriptFiles
{
    private const string ROOT = "Assets";
    internal static readonly UTF8Encoding utf8 = new(false, true);

    // 历史快照里的摘要属于旧版本。重用已知的同步基线，避免把磁盘上的未知修改当成可覆盖版本。
    public static ProjectDocument ForRestore(ProjectDocument current, ProjectDocument target)
    {
        var known = current.Scripts.ToDictionary(s => s.Id);
        var scripts = target.Scripts.Select(item =>
            known.TryGetValue(item.Id, out var now) && now.Path == item.Path
                ? item with { SourceHash = now.SourceHash } : item with { SourceHash = null }).ToArray();
        var resources = current.Resources.ToDictionary(r => r.Id);
        var restored = target.Resources.Select(item =>
            resources.TryGetValue(item.Id, out var now) && now.Path == item.Path
                ? item with { Revision = now.Revision } : item with { Revision = null }).ToArray();
        return target with { Scripts = scripts, Resources = restored };
    }

    /// <summary>保存工程内的全部脚本，校验每个源文件的磁盘版本。</summary>
    public static ProjectFile Save(ProjectFile file) => Save(file, static _ => true);

    /// <summary>只写入新脚本和当前编辑的文件，其他文件的外部改动留给下一次刷新。</summary>
    public static ProjectFile SaveEdits(ProjectFile file, Guid? editedId = null) =>
        Save(file, script => script.Path is null || script.Id == editedId);

    internal static ProjectFile Stage(ProjectFile file, ProjectWritePlan plan) => Save(file, static _ => true, plan);

    private static ProjectFile Save(ProjectFile file, Func<ScriptAsset, bool> shouldWrite, ProjectWritePlan? plan = null)
    {
        var document = ScriptAssets.Normalize(file.Document);
        var scripts = document.Scripts.ToArray();
        var sources = ScriptClassSource.UpgradeForProject(scripts);
        var paths = PlannedPaths(document, file.Path);
        var writes = new List<(string Relative, string Source, string? Previous)>();
        for (var i = 0; i < scripts.Length; i++)
        {
            var script = scripts[i];
            var source = sources[i];
            var relative = paths[i];
            var path = Resolve(file, relative);
            if (script.Missing || !shouldWrite(script))
            {
                continue;
            }
            AssetMetadata.Check(file.DirectoryPath, path, script.Id, script.Kind == "Shader" ? "Shader" : "Script");
            _ = plan?.Watch(path);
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
            Write(file, relative, source, previous, plan);
        }
        foreach (var script in scripts.Where(script => !script.Missing && script.Path is not null))
        {
            AssetMetadata.Ensure(file.DirectoryPath, Resolve(file, script.Path!), script.Id,
                script.Kind == "Shader" ? "Shader" : "Script", plan);
        }
        return Replace(file, document, scripts);
    }

    internal static string[] PlannedPaths(ProjectDocument document, string? projectPath)
    {
        var file = projectPath is null ? null : new ProjectFile(projectPath, document);
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        bool Exists(string relative)
        {
            if (file is null)
            {
                return false;
            }
            var path = Resolve(file, relative);
            return File.Exists(path) || Path.Exists(path + ".meta");
        }
        var paths = new string[document.Scripts.Length];
        for (var i = 0; i < document.Scripts.Length; i++)
        {
            var script = document.Scripts[i];
            var extension = Extension(script);
            var name = string.Concat(script.Label.Select(c => char.IsControl(c) || "/\\:*?\"<>|".Contains(c) ? '_' : c)).Trim(' ', '.');
            var directory = AssetFolders.RelativePath(document, AssetFolders.FolderOf(document, script));
            var relative = script.Path ?? $"{directory}/{name}{extension}";
            if (!relative.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException(LanguageCatalog.Format("ScriptFileExtensionMismatch", relative));
            }
            for (var n = 2; script.Path is null && (used.Contains(relative) || Exists(relative)); n++)
            {
                relative = $"{directory}/{name} {n}{extension}";
            }
            if (!used.Add(relative))
            {
                throw new InvalidDataException(LanguageCatalog.Format("ScriptFileDuplicatePath", relative));
            }
            paths[i] = relative;
        }
        return paths;
    }

    public static ProjectFile Refresh(ProjectFile file) => AssetDatabase.Refresh(file, reloadDocuments: false);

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

    internal static void Write(ProjectFile file, string relative, string source, string? previous, ProjectWritePlan? plan = null)
    {
        var path = Resolve(file, relative);
        if (plan is not null)
        {
            plan.WriteText(path, source, previous);
            return;
        }
        ProjectWritePlan.CheckRecovery(file.DirectoryPath, path);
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

    internal static string Hash(string value) => Convert.ToHexString(SHA256.HashData(utf8.GetBytes(value)));
    internal static string Extension(ScriptAsset script) => script.Kind == "Shader" ? ".hlsl" : ".cs";
}
