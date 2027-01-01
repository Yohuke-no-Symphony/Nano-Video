using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Export.Worker;
using NanoVideo.Localization;
using NanoVideo.Pipeline;

namespace NanoVideo.Export.Tests;

public sealed class ExportTargetTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-export-target-");

    [Fact]
    public async Task ApprovedOverwriteUsesTheVersionShownBeforeFreezingAndAllowsAnUnchangedFile()
    {
        var path = Path.Combine(root.FullName, "Show.mp4");
        File.WriteAllText(path, "approved");
        var selected = new ExportTarget(path);
        Assert.True(selected.Exists);
        File.WriteAllText(path, "changed while selecting quality");
        using var snapshot = await VersionExport.FreezeAsync(Project(), false);
        var tasks = new StudioTaskService();
        var stale = tasks.Submit(VideoExport.CreateTask(snapshot, selected, false, true));
        await Assert.ThrowsAsync<IOException>(() => stale.Completion);
        Assert.Equal("changed while selecting quality", File.ReadAllText(path));
        var confirmed = tasks.Submit(VideoExport.CreateTask(snapshot, new ExportTarget(path), false, true));
        await confirmed.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(StudioTaskState.Succeeded, confirmed.Snapshot.State);
        Assert.True(new FileInfo(path).Length > 32);
        Assert.Empty(root.GetDirectories(".nanovideo-*"));
    }

    [Fact]
    public async Task SiblingQueueDirectoryCannotSwallowAnExportWhenTheSnapshotIsReleased()
    {
        var project = Project();
        using var first = await VersionExport.FreezeAsync(project, false);
        using var second = await VersionExport.FreezeAsync(project, false);
        var path = Path.Combine(second.File.DirectoryPath, "Show.mp4");
        var export = new StudioTaskService().Submit(VideoExport.CreateTask(first, path, false, false));
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => export.Completion);
        Assert.Equal(LanguageCatalog.Get("ExportInvalidPath"), error.Message);
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void RedirectingTheOutputFolderCannotRedirectPublicationOrStagingCleanup()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var first = root.CreateSubdirectory("first");
        var second = root.CreateSubdirectory("second");
        var link = Path.Combine(root.FullName, "current");
        Directory.CreateSymbolicLink(link, first.FullName);
        using (var destination = new ExportDestination(Path.Combine(link, "Show.mp4"), [], false, Guid.NewGuid()))
        {
            File.WriteAllBytes(destination.TemporaryPath, [1, 2, 3]);
            Directory.Delete(link);
            Directory.CreateSymbolicLink(link, second.FullName);
            Assert.Throws<IOException>(() => destination.Commit(3, default));
        }
        Assert.Empty(first.GetFileSystemInfos());
        Assert.Empty(second.GetFileSystemInfos());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task QueuedOverwriteCannotReplaceAFileThatAppearedOrChangedWhileWaiting(bool existed)
    {
        var path = Path.Combine(root.FullName, "Show.mp4");
        if (existed)
        {
            File.WriteAllText(path, "approved");
        }
        using var snapshot = await VersionExport.FreezeAsync(Project(), false);
        var tasks = new StudioTaskService { MaximumConcurrentTasks = 1 };
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = tasks.Submit(new StudioTask("Busy", _ => release.Task));
        try
        {
            var export = tasks.Submit(VideoExport.CreateTask(snapshot, path, false, true));
            Assert.Equal(StudioTaskState.Queued, export.Snapshot.State);
            File.WriteAllText(path, "a newer cut");
            release.SetResult();
            var error = await Assert.ThrowsAsync<IOException>(() => export.Completion);
            Assert.Equal(LanguageCatalog.Get("ExportTargetChanged"), error.Message);
            Assert.Equal("a newer cut", File.ReadAllText(path));
            Assert.Empty(root.GetDirectories(".nanovideo-*"));
        }
        finally
        {
            release.TrySetResult();
            await blocker.Completion;
        }
    }

    [Fact]
    public void AChangeInTheCommitNotificationCannotOverwriteTheNewContent()
    {
        var path = Path.Combine(root.FullName, "Show.mp4");
        File.WriteAllText(path, "approved");
        using (var destination = new ExportDestination(path, [], true, Guid.NewGuid()))
        {
            File.WriteAllBytes(destination.TemporaryPath, [1, 2, 3]);
            Assert.Throws<IOException>(() => destination.Commit(3, default, () => File.WriteAllText(path, "new footage")));
        }
        Assert.Equal("new footage", File.ReadAllText(path));
        Assert.Empty(root.GetDirectories(".nanovideo-*"));
    }

    [Fact]
    public void CanonicalNamesDoNotLetTheOutputReplaceALinkedInputOnMac()
    {
        var input = Path.Combine(root.FullName, "ガ.mp4");
        var output = Path.Combine(root.FullName, "カ\u3099.mp4");
        File.WriteAllText(input, "original");
        if (OperatingSystem.IsMacOS())
        {
            var error = Assert.Throws<InvalidDataException>(() =>
            {
                using var target = new ExportDestination(output, [], true, Guid.NewGuid(), [input]);
            });
            Assert.Equal(LanguageCatalog.Get("ExportWouldOverwriteAsset"), error.Message);
        }
        else if (!File.Exists(output))
        {
            using var target = new ExportDestination(output, [], false, Guid.NewGuid(), [input]);
            File.WriteAllBytes(target.TemporaryPath, [1]);
            target.Commit(1, default);
            Assert.Equal([1], File.ReadAllBytes(output));
        }
        Assert.Equal("original", File.ReadAllText(input));
    }

    private ProjectFile Project()
    {
        var layer = new Clip(Guid.NewGuid(), "Title", ClipKind.Shape, 0, .25) { Shape = new() };
        return new(Path.Combine(root.FullName, "Show.nvproj"), new("Show", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Title", TrackKind.Standard) { Clips = [layer] }] },
            Export = new(EncodeMode: HardwareMode.Cpu)
        });
    }

    public void Dispose() => root.Delete(true);
}
