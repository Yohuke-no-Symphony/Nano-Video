using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Assets;
using NanoVideo.Desktop.ScriptProjects;
using NanoVideo.Desktop.Workbench;
using static NanoVideo.Desktop.Studio.StudioUi;

namespace NanoVideo.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly DispatcherTimer assetTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Dictionary<string, (long Size, long Modified)> observedFiles = [];
    private Task assetInspection = Task.CompletedTask;
    private bool pendingDocuments;
    private bool pendingRefresh;
    private bool pendingScripts;

    private void InitializeAssetRefresh()
    {
        assets.RefreshRequested += () => _ = RunAsync(RefreshAssetsAsync);
        Opened += () =>
        {
            observedFiles = Observe(File!);
            pendingRefresh = pendingDocuments = pendingScripts = false;
            assetTimer.Start();
        };
        assetTimer.Tick += (_, _) =>
        {
            if (assetInspection.IsCompleted)
            {
                _ = InspectAssetsAsync();
            }
        };
        Window.Activated += (_, _) => _ = InspectAssetsAsync(onActivation: true);
        Window.Closed += (_, _) => assetTimer.Stop();
    }

    private static Dictionary<string, (long Size, long Modified)> Observe(ProjectFile file)
    {
        var root = Path.Combine(file.DirectoryPath, "Assets");
        var files = new Dictionary<string, (long, long)>();
        if (Directory.Exists(root))
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(root, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.ReparsePoint
            }))
            {
                if (path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                var info = new FileInfo(path);
                files[path] = info.Exists ? (info.Length, info.LastWriteTimeUtc.Ticks) : (-1, 0);
            }
        }
        foreach (var asset in file.Document.Assets.Where(a => a.Linked))
        {
            var info = new FileInfo(asset.Path);
            files[info.FullName] = info.Exists ? (info.Length, info.LastWriteTimeUtc.Ticks) : (-1, 0);
        }
        return files;
    }

    private void RememberAssetState()
    {
        var next = File is null ? [] : Observe(File);
        pendingScripts |= ChangedPaths(observedFiles, next).Any(IsScript);
        observedFiles = next;
        pendingRefresh = pendingDocuments = false;
    }

    private static IEnumerable<string> ChangedPaths(Dictionary<string, (long Size, long Modified)> previous,
        Dictionary<string, (long Size, long Modified)> next) =>
        previous.Keys.Union(next.Keys).Where(k => next.GetValueOrDefault(k) != previous.GetValueOrDefault(k));

    private static bool IsScript(string path) => Path.GetExtension(path).ToLowerInvariant() is ".cs" or ".sksl";
    private static bool IsDocument(string path) => Path.GetExtension(path).ToLowerInvariant() is ".nvtimeline" or ".nvgraph";

    internal async Task InspectAssetsAsync(bool onActivation = false)
    {
        // 窗口重新激活时，正在运行的扫描可能尚未观察到外部编辑器的最后一次写入。
        while (!assetInspection.IsCompleted)
        {
            await assetInspection;
        }
        if (!importingMedia && File is { } current && Window.IsVisible)
        {
            assetInspection = InspectChangesAsync(current, onActivation);
            await assetInspection;
        }
    }

    private async Task InspectChangesAsync(ProjectFile current, bool onActivation)
    {
        try
        {
            var previous = observedFiles;
            var next = await Task.Run(() => Observe(current));
            if (!ReferenceEquals(current, File) || previous != observedFiles || !Window.IsVisible)
            {
                return;
            }
            var changed = ChangedPaths(previous, next).ToArray();
            if (changed.Length > 0)
            {
                pendingScripts |= changed.Any(IsScript);
                pendingRefresh |= changed.Any(path => !IsScript(path));
                pendingDocuments |= changed.Any(IsDocument);
                observedFiles = next;
                if (pendingRefresh || !host.Settings.AutoRefreshAssets)
                {
                    transport.Status = UiLanguage.Get("AssetRefreshPending");
                }
                if (!onActivation)
                {
                    return;
                }
            }
            if (!host.Settings.AutoRefreshAssets || code.HasUnappliedChanges)
            {
                return;
            }
            if (pendingRefresh && !(pendingDocuments && model.Modified))
            {
                await RefreshAssetsAsync();
            }
            else if (pendingScripts || onActivation)
            {
                await RefreshScriptsAsync();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
            or System.Text.Json.JsonException or ArgumentException)
        {
            transport.Status = error.Message;
        }
    }

    internal async Task RefreshScriptsAsync()
    {
        if (File is not { } file || code.HasUnappliedChanges)
        {
            return;
        }
        var previous = observedFiles;
        var (next, build) = await Task.Run(() =>
        {
            var document = ScriptFiles.Refresh(file).Document;
            return (document, document == file.Document ? null : ScriptVersion.Compile(document.Scripts));
        });
        if (!ReferenceEquals(file, File) || previous != observedFiles || code.HasUnappliedChanges ||
            !Window.IsVisible || !host.Settings.AutoRefreshAssets)
        {
            return;
        }
        pendingScripts = false;
        if (next != file.Document)
        {
            currentVersion = build;
            Edit(next);
        }
    }

    internal async Task RefreshAssetsAsync()
    {
        if (File is null || !await CanDiscardCode() || File is not { } file)
        {
            return;
        }
        if (code.HasUnappliedChanges)
        {
            code.Clear();
        }
        var reload = !model.Modified;
        var previous = observedFiles;
        var verifyRevisions = !reload && !pendingDocuments;
        var (snapshot, documentsChanged) = await Task.Run(() =>
        {
            var next = Observe(file);
            var changed = ChangedPaths(previous, next).Any(IsDocument) ||
                verifyRevisions && TimelineFiles.HasExternalChanges(file);
            return (next, changed);
        });
        if (!ReferenceEquals(file, File) || code.HasUnappliedChanges)
        {
            return;
        }
        pendingDocuments |= documentsChanged;
        if (pendingDocuments && !reload)
        {
            pendingRefresh = true;
            if (await Choose(Window, UiLanguage.Get("ExternalFilesChanged"), UiLanguage.Get("BackupBeforeReload"),
                    UiLanguage.Get("BackupReload"), UiLanguage.Get("Cancel")) != 1 ||
                !ReferenceEquals(file, File) || code.HasUnappliedChanges)
            {
                return;
            }
            ProjectStore.Backup(file, host.Settings.BackupCount);
            reload = true;
        }
        var refreshed = await Task.Run(() => AssetDisk.Refresh(file, reload));
        if (!ReferenceEquals(file, File) || code.HasUnappliedChanges)
        {
            return;
        }
        var result = refreshed.Document;
        // 扫描期间新到达的文件仍需在下一轮被发现。
        observedFiles = snapshot;
        pendingRefresh = pendingDocuments = pendingScripts = false;
        if (result.TimelineId != Document.TimelineId)
        {
            ActivateTimeline(result);
        }
        else
        {
            Apply(result);
        }
        if (model.ScriptProjectError is not null || !System.IO.File.Exists(ScriptWorkspace.ProjectPath(file)))
        {
            MaintainScriptProject(force: true);
        }
    }

    private void EditAssetTree(ProjectDocument next)
    {
        if (File is { } current)
        {
            if (pendingDocuments)
            {
                throw new InvalidDataException(UiLanguage.Get("RefreshFilesFirst"));
            }
            next = AssetOperations.Apply(current, next);
        }
        Edit(next);
        RememberAssetState();
    }
}
