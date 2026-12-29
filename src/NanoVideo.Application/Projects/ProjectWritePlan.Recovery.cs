using System.Text.Json;
using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

public sealed partial class ProjectWritePlan
{
    private const string RECOVERY_STATE = "pending.json";

    /// <summary>在核对文件修订之前优先报告中断批次，避免把它误报为普通外部修改。</summary>
    public static void CheckRecovery(ProjectFile file)
    {
        var document = file.Document;
        var paths = document.Timelines.Select(t => t.Path)
            .Concat(document.Graphs.Select(g => g.Path))
            .Concat(document.Scripts.Select(s => s.Path))
            .Concat(document.Resources.Select(r => r.Path))
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .SelectMany(path => new[] { path!, path + ".meta" });
        CheckRecovery(file.DirectoryPath, paths.Prepend(file.Path));
    }

    /// <summary>只检查未完成批次的写入范围。诊断文件只作比较，不能据此改写或删除用户文件。</summary>
    public static void CheckRecovery(string directory, params IEnumerable<string> targets)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }
        var root = Path.GetFullPath(directory);
        string[]? paths = null;
        foreach (var stage in Directory.EnumerateDirectories(root, ".nv-write-*"))
        {
            if (!Guid.TryParseExact(Path.GetFileName(stage)[".nv-write-".Length..], "N", out _))
            {
                continue;
            }
            var record = Path.Combine(stage, RECOVERY_STATE);
            if (!File.Exists(record))
            {
                continue;
            }
            paths ??= targets.Select(path => Path.GetFullPath(path, root)).ToArray();
            try
            {
                AssetDisk.CheckPath(root, record);
                var state = JsonFile.Read<ProjectRecoveryState>(record);
                var affected = FullPaths(state.Targets);
                if (paths.Any(path => affected.Any(item => Overlap(path, item))))
                {
                    throw new ProjectRecoveryException(stage, FullPaths(state.Remaining), null,
                        FullPaths(state.Committed), FullPaths(state.Restored));
                }
            }
            catch (FileNotFoundException) when (!File.Exists(record))
            {
                // 另一进程刚刚完成发布。
            }
            catch (DirectoryNotFoundException) when (!Directory.Exists(stage))
            {
            }
            catch (Exception error) when (error is JsonException or InvalidDataException or ArgumentException)
            {
                throw new ProjectRecoveryException(stage, paths, error);
            }
        }

        string[] FullPaths(string[]? relative)
        {
            if (relative is null || relative.Any(path => string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path) ||
                path.Split(['/', '\\']).Any(part => part is "" or "." or "..")))
            {
                throw new InvalidDataException(LanguageCatalog.Get("ProjectPathOutsideFolder"));
            }
            return relative.Select(path => Path.GetFullPath(path, root)).ToArray();
        }

        static bool Overlap(string a, string b) =>
            a.Equals(b, StringComparison.OrdinalIgnoreCase) ||
            a.StartsWith(b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
            b.StartsWith(a + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private IEnumerable<string> Destinations() => changes.Keys
        .Concat(changes.Values.Where(change => change.Relocation).Select(change => change.Source));

    private void PrepareJournal()
    {
        token.ThrowIfCancellationRequested();
        if (changes.Count == 0)
        {
            return;
        }
        CheckRecovery(root, Destinations());
        JsonFile.Write(Path.Combine(staging, "recovery.json"), changes.Values.ToArray(), false);
    }

    private void MarkPending(IEnumerable<string> committed, IEnumerable<string> restored, IEnumerable<string> remaining)
    {
        if (changes.Count == 0)
        {
            return;
        }
        string[] Relative(IEnumerable<string> paths) =>
            paths.Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/')).ToArray();
        var state = new ProjectRecoveryState(Relative(Destinations()), Relative(committed), Relative(restored), Relative(remaining));
        JsonFile.Write(Path.Combine(staging, RECOVERY_STATE), state);
    }

    private ProjectRecoveryException PreserveRecovery(IEnumerable<PlannedWrite> applied, List<string> remaining, Exception error)
    {
        keepRecovery = true;
        var committed = applied.Reverse().Select(change => change.Destination).ToArray();
        var restored = committed.Except(remaining, StringComparer.OrdinalIgnoreCase).ToArray();
        try
        {
            MarkPending(committed, restored, remaining);
        }
        catch (Exception journalError) when (journalError is IOException or UnauthorizedAccessException)
        {
            // 例如磁盘已满，仍保留发布前的清单和全部原件。
            error = new AggregateException(error, journalError);
        }
        return new ProjectRecoveryException(staging, remaining, error, committed, restored);
    }
}
