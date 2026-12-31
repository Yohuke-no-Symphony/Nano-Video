using NanoVideo.Localization;

namespace NanoVideo.Application.Projects;

/// <summary>Stages changes inside the project, rechecks the baseline before publishing and rolls back only files still owned by this write.</summary>
public sealed partial class ProjectWritePlan : IDisposable
{
    private readonly string root;
    private readonly string staging;
    private readonly CancellationToken token;
    private readonly HashSet<string> directories = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string?> originals = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, PlannedWrite> changes = new(StringComparer.OrdinalIgnoreCase);
    private bool keepRecovery;
    private bool disposed;
    private bool started;

    private ProjectWritePlan(ProjectFile file, CancellationToken token)
    {
        this.token = token;
        root = Path.GetFullPath(file.DirectoryPath);
        staging = Path.Combine(root, $".nv-write-{Guid.NewGuid():N}");
        Result = file;
    }

    public ProjectFile Result { get; private set; }
    public IReadOnlyList<string> Paths => changes.Keys.ToArray();

    public static ProjectWritePlan Prepare(ProjectFile file, CancellationToken token = default) =>
        Stage(file, false, token);

    public static ProjectWritePlan PrepareRefresh(ProjectFile file, bool reloadDocuments,
        CancellationToken token = default, Action<int, int, string>? progress = null)
    {
        var plan = new ProjectWritePlan(file, token);
        try
        {
            plan.GuardManifest();
            plan.Result = new AssetScan(file).Run(false, reloadDocuments, token, progress);
            AssetDatabase.WriteMetadata(plan.Result, null, plan, updateExisting: false);
            plan.PrepareJournal();
            return plan;
        }
        catch
        {
            plan.Dispose();
            throw;
        }
    }

    public static ProjectWritePlan PrepareResources(ProjectFile file, CancellationToken token = default) =>
        Stage(file, true, token);

    private static ProjectWritePlan Stage(ProjectFile file, bool resourcesOnly, CancellationToken token)
    {
        var plan = new ProjectWritePlan(file, token);
        try
        {
            token.ThrowIfCancellationRequested();
            plan.GuardManifest();
            plan.Result = resourcesOnly && file.PendingRigFiles is null
                ? AssetDatabase.SaveResources(file, plan)
                : ProjectStore.Stage(file, plan);
            plan.SetManifestRevision();
            plan.PrepareJournal();
            return plan;
        }
        catch
        {
            plan.Dispose();
            throw;
        }
    }

    internal void GuardManifest()
    {
        CheckRecovery(root, Result.Path);
        var current = Watch(Result.Path);
        if (Result.ManifestRevision is { } expected && current != expected)
        {
            if (current is not null && !ProjectStore.IsSupported(Result.Path))
            {
                throw new InvalidDataException(LanguageCatalog.Get("ProjectUnsupportedOverwrite"));
            }
            throw Changed(Result.Path);
        }
    }

    internal void SetManifestRevision() => Result = Result with { ManifestRevision = Revision(Result.Path) };

    internal void MakeDirectory(string path)
    {
        token.ThrowIfCancellationRequested();
        for (var current = Path.GetFullPath(path); current != root && !Directory.Exists(current);
             current = Path.GetDirectoryName(current)!)
        {
            AssetDisk.CheckPath(root, current);
            if (File.Exists(current))
            {
                throw Changed(current);
            }
            directories.Add(current);
        }
    }

    internal bool IsStaged(string path) => changes.ContainsKey(path);

    internal bool Exists(string path) => changes.ContainsKey(path) || directories.Contains(path) || Path.Exists(path);

    internal string? Revision(string path) => changes.TryGetValue(path, out var change) ? change.Revision : Watch(path);

    internal string? Watch(string path)
    {
        token.ThrowIfCancellationRequested();
        AssetDisk.CheckPath(root, path);
        if (!originals.TryGetValue(path, out var revision))
        {
            revision = TimelineFiles.Revision(path);
            originals.Add(path, revision);
        }
        return revision;
    }

    internal void WriteJson<T>(string path, T value, bool overwrite = true)
    {
        var previous = Watch(path);
        if (!overwrite && previous is not null)
        {
            throw Changed(path);
        }
        var source = StageName();
        JsonFile.Write(source, value, false);
        Add(source, path, previous, false);
    }

    internal void WriteText(string path, string source, string? expected)
    {
        var previous = Watch(path);
        if ((File.Exists(path) ? ScriptFiles.Hash(File.ReadAllText(path, ScriptFiles.utf8)) : null) != expected)
        {
            throw Changed(path);
        }
        var temp = StageName();
        using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            stream.Write(ScriptFiles.utf8.GetBytes(source));
            stream.Flush(true);
        }
        Add(temp, path, previous, false);
    }

    internal void Relocate(string from, string to)
    {
        if (Watch(to) is not null || Watch(from) is null)
        {
            throw Changed(to);
        }
        Add(from, to, null, true);
    }

    private string StageName()
    {
        Directory.CreateDirectory(staging);
        return Path.Combine(staging, $"{Guid.NewGuid():N}.new");
    }

    private void Add(string source, string destination, string? previous, bool relocate, bool media = false)
    {
        var revision = relocate ? Watch(source) : media ? "media/" + AssetDisk.Stamp(source) : TimelineFiles.Revision(source);
        if (revision is null || changes.ContainsKey(destination))
        {
            throw Changed(destination);
        }
        if (revision == previous)
        {
            File.Delete(source);
            return;
        }
        MakeDirectory(Path.GetDirectoryName(destination)!);
        changes.Add(destination, new(source, destination, Path.Combine(staging, $"{Guid.NewGuid():N}.old"),
            previous, revision, relocate));
    }

    public void Check()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        token.ThrowIfCancellationRequested();
        CheckRecovery(root, Destinations());
        foreach (var (path, revision) in originals)
        {
            token.ThrowIfCancellationRequested();
            Verify(path, revision);
        }
    }

    public ProjectFile Commit(Action<string>? beforePublish = null, Action<ProjectFile>? afterPublish = null)
    {
        if (started)
        {
            throw new InvalidOperationException(LanguageCatalog.Get("ProjectWriteCompleted"));
        }
        Check();
        started = true;
        MarkPending([], [], Destinations());
        var applied = new Stack<PlannedWrite>();
        var added = new Stack<string>();
        try
        {
            foreach (var directory in directories.OrderBy(d => d.Length))
            {
                AssetDisk.CheckPath(root, directory);
                if (!Directory.Exists(directory))
                {
                    Directory.CreateDirectory(directory);
                    added.Push(directory);
                }
            }
            foreach (var change in changes.Values)
            {
                beforePublish?.Invoke(change.Destination);
                Verify(change.Destination, change.Previous);
                Verify(change.Source, change.Revision);
                if (change.Previous is null)
                {
                    File.Move(change.Source, change.Destination, false);
                }
                else
                {
                    File.Replace(change.Source, change.Destination, change.Backup);
                }
                applied.Push(change);
                if (change.Previous is not null && TimelineFiles.Revision(change.Backup) != change.Previous)
                {
                    throw Changed(change.Destination);
                }
            }
            foreach (var change in changes.Values)
            {
                Verify(change.Destination, change.Revision);
            }
            afterPublish?.Invoke(Result);
            if (changes.Count != 0)
            {
                File.Delete(Path.Combine(staging, RECOVERY_STATE));
            }
            return Result;
        }
        catch (Exception error)
        {
            var remaining = Rollback(applied, added);
            if (remaining.Count != 0)
            {
                throw PreserveRecovery(applied, remaining, error);
            }
            throw;
        }
    }

    private List<string> Rollback(Stack<PlannedWrite> applied, Stack<string> added)
    {
        var failures = new List<string>();
        foreach (var change in applied)
        {
            try
            {
                Verify(change.Destination, change.Revision);
                if (change.Relocation)
                {
                    Verify(change.Source, null);
                    File.Move(change.Destination, change.Source, false);
                }
                else if (change.Previous is not null)
                {
                    AssetDisk.CheckPath(root, change.Backup);
                    File.Move(change.Backup, change.Destination, true);
                }
                else
                {
                    File.Delete(change.Destination);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                failures.Add(change.Destination);
            }
        }
        foreach (var directory in added)
        {
            try
            {
                AssetDisk.CheckPath(root, directory);
                if (Directory.Exists(directory) && !Directory.EnumerateFileSystemEntries(directory).Any())
                {
                    Directory.Delete(directory);
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                failures.Add(directory);
            }
        }
        return failures;
    }

    private void Verify(string path, string? revision)
    {
        AssetDisk.CheckPath(root, path);
        var actual = revision?.StartsWith("media/", StringComparison.Ordinal) == true && File.Exists(path)
            ? "media/" + AssetDisk.Stamp(path) : TimelineFiles.Revision(path);
        if (Directory.Exists(path) || actual != revision)
        {
            throw Changed(path);
        }
    }

    private IOException Changed(string path) =>
        new(LanguageCatalog.Format("ProjectFileExternalChanges", Path.GetRelativePath(root, path)));

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        if (!keepRecovery && Directory.Exists(staging))
        {
            Directory.Delete(staging, true);
        }
    }
}
