using VisualMusic.Desktop.Assets;
using Avalonia.Threading;
using VisualMusic.Application.Projects;
using VisualMusic.Core.Projects;
using VisualMusic.Graph;
using static VisualMusic.Desktop.Studio.StudioUi;

namespace VisualMusic.Desktop.Studio;

internal sealed partial class StudioController
{
    private readonly DispatcherTimer assetTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private Dictionary<string, (long Size, long Modified)> observedFiles = [];
    private Task assetInspection = Task.CompletedTask;
    private bool pendingDocuments;
    private bool pendingRefresh;

    private void InitializeAssetRefresh()
    {
        assets.RefreshRequested += () => _ = RunAsync(RefreshAssetsAsync);
        Opened += () =>
        {
            RememberAssetState();
            assetTimer.Start();
        };
        assetTimer.Tick += (_, _) =>
        {
            if (assetInspection.IsCompleted)
            {
                _ = InspectAssetsAsync();
            }
        };
        Window.Activated += (_, _) => _ = InspectAssetsAsync();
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
        observedFiles = File is null ? [] : Observe(File);
        pendingRefresh = pendingDocuments = false;
    }

    internal async Task InspectAssetsAsync()
    {
        // 窗口重新激活时，正在运行的扫描可能尚未观察到外部编辑器的最后一次写入。
        while (!assetInspection.IsCompleted)
        {
            await assetInspection;
        }
        if (File is { } current && Window.IsVisible)
        {
            assetInspection = InspectChangesAsync(current);
            await assetInspection;
        }
    }

    private async Task InspectChangesAsync(ProjectFile current)
    {
        try
        {
            var previous = observedFiles;
            var next = await Task.Run(() => Observe(current));
            if (current != File || previous != observedFiles)
            {
                return;
            }
            var changed = previous.Keys.Union(next.Keys)
                .Where(k => next.GetValueOrDefault(k) != previous.GetValueOrDefault(k)).ToArray();
            if (changed.Length > 0)
            {
                pendingRefresh = true;
                pendingDocuments |= changed.Any(p => Path.GetExtension(p).ToLowerInvariant() is ".vmtimeline" or ".vmgraph");
                observedFiles = next;
                transport.Status = "工程资产有更改，等待刷新";
                return;
            }
            if (pendingRefresh && host.Settings.AutoRefreshAssets && !code.HasUnappliedChanges &&
                !(pendingDocuments && model.Modified))
            {
                await RefreshAssetsAsync();
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException
            or System.Text.Json.JsonException or ArgumentException)
        {
            transport.Status = error.Message;
        }
    }

    internal async Task RefreshAssetsAsync()
    {
        if (File is not { } file || !await CanDiscardCode())
        {
            return;
        }
        var reload = !model.Modified;
        var snapshot = Observe(file);
        pendingDocuments |= snapshot.Keys.Union(observedFiles.Keys).Any(k =>
            Path.GetExtension(k).ToLowerInvariant() is ".vmtimeline" or ".vmgraph" &&
            snapshot.GetValueOrDefault(k) != observedFiles.GetValueOrDefault(k));
        if (pendingDocuments && model.Modified)
        {
            if (await Choose(Window, "时间轴或图文件已更改", "重新加载前会将当前编辑内容写入工程备份。", "备份并重新加载", "取消") != 1)
            {
                return;
            }
            ProjectStore.Backup(file, host.Settings.BackupCount);
            reload = true;
        }
        var refreshed = await Task.Run(() => AssetDisk.Refresh(file, reload));
        if (file != File)
        {
            return;
        }
        var result = refreshed.Document;
        if (result.Graph is null)
        {
            result = result with { Graph = NodeCatalog.Default() };
        }
        // 扫描期间新到达的文件仍需在下一轮被发现。
        observedFiles = snapshot;
        pendingRefresh = pendingDocuments = false;
        if (result.TimelineId != Document.TimelineId)
        {
            ActivateTimeline(result);
        }
        else
        {
            Apply(result);
        }
    }

    private void EditAssetTree(ProjectDocument next)
    {
        if (File is { } current)
        {
            if (pendingDocuments)
            {
                throw new InvalidDataException("请先刷新外部修改的时间轴或图文件。");
            }
            next = AssetOperations.Apply(current, next);
        }
        Edit(next);
        RememberAssetState();
    }
}
