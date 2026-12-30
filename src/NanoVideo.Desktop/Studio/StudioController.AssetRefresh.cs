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
        var manifest = new FileInfo(file.Path);
        files[file.Path] = manifest.Exists ? (manifest.Length, manifest.LastWriteTimeUtc.Ticks) : (-1, 0);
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

    private static bool IsScript(string path) => Path.GetExtension(path).ToLowerInvariant() is ".cs" or ".hlsl";
    private static bool IsDocument(string path) => Path.GetExtension(path).ToLowerInvariant() is
        ".nvproj" or ".nvtimeline" or ".nvgraph" or ".nvmat" or ".nvstyle";

    internal async Task InspectAssetsAsync(bool onActivation = false)
    {
        // 窗口重新激活时，正在运行的扫描可能尚未观察到外部编辑器的最后一次写入。
        while (!assetInspection.IsCompleted)
        {
            await assetInspection;
        }
        if (!closing && !Operations.IsEditingRestricted && File is { } current && Window.IsVisible)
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
            if (!ReferenceEquals(current, File) || previous != observedFiles || !Window.IsVisible ||
                Operations.IsEditingRestricted)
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
                await RefreshAssetsAsync(automatic: true);
            }
            else if (pendingScripts || onActivation)
            {
                try
                {
                    await RefreshScriptsAsync();
                }
                catch (OperationCanceledException) when (ReferenceEquals(current, File))
                {
                    // 用户取消后等下一次外部修改或重新激活，避免定时器立即重启编译。
                    pendingScripts = false;
                }
            }
        }
        catch (OperationCanceledException)
        {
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
        await Operations.RunAsync("Tasks.RefreshScripts", async context =>
        {
            var token = context.CancellationToken;
            var (next, build) = await Task.Run(() =>
            {
                var document = ScriptFiles.Refresh(file).Document;
                if (document.Scripts.SequenceEqual(file.Document.Scripts) &&
                    document.Resources.Where(r => r.Extension == ".hlsli").SequenceEqual(file.Document.Resources.Where(r => r.Extension == ".hlsli")))
                {
                    return (file.Document, (ScriptVersion?)null);
                }
                context.ReportProgress(new("Tasks.CompileScripts"));
                return (document, ScriptVersion.Compile(document.Scripts, token, document.Resources, document.Graphs));
            }, token);
            if (!ReferenceEquals(file, File) || previous != observedFiles || code.HasUnappliedChanges ||
                !Window.IsVisible || !host.Settings.AutoRefreshAssets)
            {
                return;
            }
            context.EnterCommit();
            pendingScripts = false;
            if (next != file.Document)
            {
                currentVersion = build;
                Edit(next, null, record: false);
            }
        }, restrictEditing: false, canCancel: true, keepHistory: false, resource: file.Path);
    }

    internal Task RefreshAssetsAsync() => RefreshAssetsAsync(automatic: false);

    private async Task RefreshAssetsAsync(bool automatic)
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
        Dictionary<string, (long Size, long Modified)>? inspected = null;
        if (!reload && !pendingDocuments)
        {
            var previous = observedFiles;
            var (snapshot, changed) = await Operations.RunAsync("Tasks.CheckAssets", context => Task.Run(() =>
            {
                var next = Observe(file);
                return (next, ChangedPaths(previous, next).Any(IsDocument) || TimelineFiles.HasExternalChanges(file));
            }, context.CancellationToken), keepHistory: false);
            if (!ReferenceEquals(file, File) || code.HasUnappliedChanges)
            {
                return;
            }
            inspected = snapshot;
            pendingDocuments |= changed;
        }
        var backup = pendingDocuments && !reload;
        if (backup)
        {
            pendingRefresh = true;
            if (await Choose(Window, UiLanguage.Get("ExternalFilesChanged"), UiLanguage.Get("BackupBeforeReload"),
                    UiLanguage.Get("BackupReload"), UiLanguage.Get("Cancel")) != 1 ||
                !ReferenceEquals(file, File) || code.HasUnappliedChanges)
            {
                return;
            }
        }
        var backupCount = host.Settings.BackupCount;
        await Operations.RunAsync("Tasks.RefreshAssets", async context =>
        {
            if (!ReferenceEquals(file, File) || code.HasUnappliedChanges)
            {
                return;
            }
            var (snapshot, refreshed) = await Task.Run(() =>
            {
                if (backup)
                {
                    context.ReportProgress(new("Tasks.BackupProject"));
                    ProjectStore.Backup(file, backupCount);
                    context.ReportProgress(new());
                }
                // 扫描期间新到达的文件仍需在下一轮被发现。
                var next = inspected ?? Observe(file);
                var source = file;
                if (TimelineFiles.ManifestChanged(file))
                {
                    if (!reload && !backup)
                    {
                        throw new IOException(UiLanguage.Get("ExternalChangesPending"));
                    }
                    source = ProjectStore.Open(file.Path);
                    if (source.Document.TimelineId != file.Document.TimelineId &&
                        source.Document.Timelines.Any(t => t.Id == file.Document.TimelineId))
                    {
                        source = source with { Document = TimelineFiles.Select(source.Document, file.Document.TimelineId) };
                    }
                }
                return (next, AssetDisk.Refresh(source, reload || backup));
            }, context.CancellationToken);
            if (!ReferenceEquals(file, File) || code.HasUnappliedChanges)
            {
                return;
            }
            context.EnterCommit();
            File = refreshed;
            var result = refreshed.Document;
            observedFiles = snapshot;
            pendingRefresh = pendingDocuments = pendingScripts = false;
            if (result.TimelineId != Document.TimelineId)
            {
                ActivateTimeline(result);
            }
            else
            {
                historyNeedsRebase = true;
                Apply(result);
            }
            if (model.ScriptProjectError is not null || !System.IO.File.Exists(ScriptWorkspace.ProjectPath(file)) ||
                !System.IO.File.Exists(ScriptWorkspace.SolutionPath(file)))
            {
                await SyncScriptProjectAsync(File!);
            }
        }, canCancel: !backup && !automatic, keepHistory: !automatic);
    }

    private void EditAssetTree(ProjectDocument next)
    {
        var removed = false;
        if (File is { } current)
        {
            if (pendingDocuments)
            {
                throw new InvalidDataException(UiLanguage.Get("RefreshFilesFirst"));
            }
            next = AssetOperations.Apply(current, next);
            var previous = current.Document;
            removed = previous.Folders.Length > next.Folders.Length || previous.Scripts.Length > next.Scripts.Length ||
                previous.Assets.Length > next.Assets.Length || previous.Timelines.Length > next.Timelines.Length ||
                previous.Graphs.Length > next.Graphs.Length || previous.Resources.Length > next.Resources.Length;
            foreach (var folder in next.Folders.Where(item => previous.Folders.All(old => old.Id != item.Id)))
            {
                generatedAssets.Add(folder.Id);
            }
        }
        var action = next.Folders.Length > Document.Folders.Length ? "ProjectFolder" : "HistoryOrganize";
        Edit(next, action, record: !removed);
        RememberAssetState();
    }
}
