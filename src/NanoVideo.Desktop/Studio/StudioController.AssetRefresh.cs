using Avalonia.Threading;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Assets;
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
    private string? inspectionFailure;
    private bool pendingDocuments;
    private bool pendingRefresh;
    private bool pendingScripts;

    private void InitializeAssetRefresh()
    {
        assets.RefreshRequested += () => _ = RunAsync(RefreshAssetsAsync);
        Opened += () =>
        {
            inspectionFailure = null;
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

    internal static Dictionary<string, (long Size, long Modified)> Observe(ProjectFile file)
    {
        var root = Path.Combine(file.DirectoryPath, "Assets");
        var files = new Dictionary<string, (long, long)>();
        files[file.Path] = FileStamp(file.Path);
        if (Directory.Exists(root))
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(root, "*", new EnumerationOptions
            {
                RecurseSubdirectories = true, AttributesToSkip = FileAttributes.Hidden | FileAttributes.ReparsePoint
            }))
            {
                if (Path.GetFileName(path).StartsWith(".nvimport-", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                files[path] = FileStamp(path);
            }
        }
        return files;
    }

    private static (long Size, long Modified) FileStamp(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? (info.Length, info.LastWriteTimeUtc.Ticks) : (-1, 0);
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

    private static bool ContentChanged(ProjectFile file, string path,
        Dictionary<string, (long Size, long Modified)> previous, Dictionary<string, (long Size, long Modified)> next) =>
        !previous.TryGetValue(path, out var before) || !next.TryGetValue(path, out var after) ||
        before.Size != after.Size || !AssetDatabase.MatchesSavedContent(file, path);

    private static bool IsScript(string path) => Path.GetExtension(path).ToLowerInvariant() is ".cs" or ".hlsl";
    private static bool IsDocument(string path) => Path.GetExtension(path).ToLowerInvariant() is
        ".nvproj" or ".nvasset" or ".asmdef" or ".asmref" or ".nvtimeline" or ".nvgraph" or ".nvmat" or ".nvstyle" or ".nvrig" or ".nvpose" or ".nvanim" or ".nvcontroller";

    internal async Task InspectAssetsAsync(bool onActivation = false)
    {
        // An active scan may miss the external editor's final write when the window regains focus.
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
        var project = ProjectId;
        string? failure = null;
        try
        {
            var previous = observedFiles;
            var verifyScripts = onActivation && host.Settings.AutoRefreshAssets && !code.HasUnappliedChanges && !pendingScripts;
            var (next, changed, scriptsChanged) = await Task.Run(() =>
            {
                var snapshot = Observe(current);
                var touched = ChangedPaths(previous, snapshot).ToArray();
                var paths = touched.Where(path => ContentChanged(current, path, previous, snapshot)).ToArray();
                // Editors can preserve timestamps. Check just the compiler inputs before paying for a full asset scan.
                var refresh = verifyScripts && (paths.Length > 0 ||
                    snapshot.Keys.Count(IsScript) != current.Document.Scripts.Count(s => !s.Missing && s.Path is not null) ||
                    AssetDatabase.HasExternalScriptChanges(current));
                return (touched.Length == 0 ? previous : snapshot, paths, refresh);
            });
            if (!ReferenceEquals(current, File) || previous != observedFiles || !Window.IsVisible ||
                Operations.IsEditingRestricted)
            {
                return;
            }
            // Remember timestamp-only writes too so the timer does not keep hashing the same file.
            observedFiles = next;
            if (changed.Length > 0)
            {
                var alreadyPending = pendingRefresh || !host.Settings.AutoRefreshAssets && pendingScripts;
                pendingScripts |= changed.Any(IsScript);
                pendingRefresh |= changed.Any(path => !IsScript(path));
                pendingDocuments |= changed.Any(IsDocument);
                if (!alreadyPending && (pendingRefresh || !host.Settings.AutoRefreshAssets))
                {
                    LogEditorMessage("Info", "Asset", UiLanguage.Get("AssetRefreshPending"));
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
            else if (pendingScripts || scriptsChanged)
            {
                try
                {
                    await RefreshScriptSnapshotAsync();
                }
                catch (OperationCanceledException) when (ReferenceEquals(current, File))
                {
                    // After cancellation wait for another external edit or activation so the timer cannot immediately restart compilation.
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
            failure = error.Message;
            if (project == ProjectId && !closing && failure != inspectionFailure)
            {
                LogEditorMessage("Error", "Asset", failure, stack: error.StackTrace);
            }
        }
        finally
        {
            if (project == ProjectId)
            {
                inspectionFailure = failure;
            }
        }
    }

    internal async Task RefreshScriptsAsync()
    {
        // The activating window can already be scanning an earlier disk revision. Queue a fresh read after that scan.
        while (!assetInspection.IsCompleted)
        {
            await assetInspection;
        }
        assetInspection = RefreshScriptSnapshotAsync();
        await assetInspection;
    }

    private async Task RefreshScriptSnapshotAsync()
    {
        // Opening a project can still publish normalized ports and replace the file snapshot.
        await compilation;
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
                if (document.Resources.Where(AssetDatabase.IsScriptInput).SequenceEqual(file.Document.Resources.Where(AssetDatabase.IsScriptInput)) &&
                    document.Scripts.Length == file.Document.Scripts.Length &&
                    document.Scripts.Zip(file.Document.Scripts).All(pair =>
                        pair.First == pair.Second with { SourceHash = pair.First.SourceHash }))
                {
                    // An IDE can save the draft we just compiled. Keep the active version and its evaluated frame.
                    var same = document.Scripts.SequenceEqual(file.Document.Scripts);
                    return (same ? file.Document : file.Document with { Scripts = document.Scripts }, (ScriptVersion?)null);
                }
                context.ReportProgress(new("Tasks.CompileScripts"));
                return (document, ScriptVersion.Compile(document.Scripts, token, document.Resources, document.Graphs, file.DirectoryPath));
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
                if (build is null)
                {
                    model.Project = next;
                    File = file with { Document = next };
                    ScheduleImports();
                }
                else
                {
                    currentVersion = build;
                    Edit(next, null, record: false);
                }
            }
        }, restrictEditing: false, canCancel: true, keepHistory: false, resource: file.Path);
    }

    private static bool IsAssetIndexCurrent(ProjectFile file, IReadOnlyCollection<AssetInfo> assets,
        Dictionary<string, (long Size, long Modified)> previous)
    {
        var next = Observe(file);
        if (next.Count != previous.Count || ChangedPaths(previous, next).Any(path => ContentChanged(file, path, previous, next)))
        {
            return false;
        }

        // Opening without auto-refresh observes unregistered files too. Check coverage against the published tree.
        var count = 0;
        foreach (var asset in assets)
        {
            if (asset.Id == AssetFolders.Root || asset.Path is null || asset.ParentAssetId is not null)
            {
                continue;
            }
            var path = Path.GetFullPath(asset.Path, file.DirectoryPath);
            if (!next.ContainsKey(path))
            {
                if (asset.Missing)
                {
                    continue;
                }
                return false;
            }
            if (asset.Missing || !next.ContainsKey(path + ".meta"))
            {
                return false;
            }
            count++;
        }
        // A tool can replace a document or script while preserving its length and timestamp.
        return count == next.Keys.Count(path => path != file.Path && !path.EndsWith(".meta", StringComparison.OrdinalIgnoreCase))
            && !TimelineFiles.HasExternalChanges(file) && !ScriptFiles.HasExternalChanges(file);
    }

    private bool NeedsScriptProjectSync(ProjectFile file) => model.ScriptProjectError is not null ||
        !System.IO.File.Exists(ScriptWorkspace.ProjectPath(file)) || !System.IO.File.Exists(ScriptWorkspace.SolutionPath(file));

    internal async Task RefreshAssetsAsync()
    {
        if (File is not { } file)
        {
            return;
        }
        if (!HasPendingRefresh)
        {
            var previous = observedFiles;
            var indexed = assets.Model.IndexedAssets;
            var current = await Task.Run(() => IsAssetIndexCurrent(file, indexed, previous));
            if (!ReferenceEquals(file, File) || closing)
            {
                return;
            }
            if (current && previous == observedFiles && !HasPendingRefresh)
            {
                if (NeedsScriptProjectSync(file))
                {
                    await Operations.RunAsync("Tasks.SyncScripts", _ => ReferenceEquals(file, File)
                        ? SyncScriptProjectAsync(file) : Task.CompletedTask, keepHistory: false);
                }
                return;
            }
        }
        await RefreshAssetsAsync(automatic: false);
    }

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
            var (snapshot, prepared) = await Task.Run(() =>
            {
                if (backup)
                {
                    context.ReportProgress(new("Tasks.BackupProject"));
                    ProjectStore.Backup(file, backupCount);
                    context.ReportProgress(new());
                }
                // The next scan must discover files that arrived during this scan.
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
                return (next, ProjectWritePlan.PrepareRefresh(source, reload || backup, context.CancellationToken,
                    (count, total, path) => context.ReportProgress(new("Tasks.IndexAssets", count, total, path))));
            }, context.CancellationToken);
            using var staged = prepared;
            if (!ReferenceEquals(file, File) || code.HasUnappliedChanges)
            {
                return;
            }
            context.EnterCommit();
            var refreshed = await Task.Run(() =>
            {
                var result = prepared.Commit();
                // Merge only our own sidecars. External edits during indexing must remain visible to the next scan.
                foreach (var path in prepared.Paths)
                {
                    snapshot[path] = FileStamp(path);
                }
                return result;
            });
            if (!ReferenceEquals(file, File))
            {
                return;
            }
            File = refreshed;
            importedInputs = null;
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
            if (NeedsScriptProjectSync(file))
            {
                await SyncScriptProjectAsync(File!);
            }
        }, canCancel: !backup && !automatic, keepHistory: !automatic);
    }

    private void EditAssetTree(ProjectDocument next)
    {
        var removed = false;
        ImportedFiles? historyFiles = null;
        if (File is { } current)
        {
            if (pendingDocuments)
            {
                throw new InvalidDataException(UiLanguage.Get("RefreshFilesFirst"));
            }
            next = AssetOperations.Apply(current, next, out historyFiles);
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
        Edit(next, action, historyFiles, record: !removed || historyFiles is not null);
        RememberAssetState();
    }
}
