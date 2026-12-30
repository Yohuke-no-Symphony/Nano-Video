using System.Text.Json.Nodes;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Media;
using NanoVideo.Media.Tests;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class VersionExportTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nanovideo-version-export-");

    [Fact]
    public async Task ObsoleteAudioMarkerCannotBlockSilentExportButALiveBindingStillRequiresItsAsset()
    {
        using var audio = new AudioFixture();
        var shape = new Clip(Guid.NewGuid(), "Card", ClipKind.Shape, 0, .25)
        {
            Shape = new() { Fill = 0xFFFF0000 }, Box = new(32, 32)
        };
        var track = new Track(Guid.NewGuid(), "Visuals", TrackKind.Standard) { Clips = [shape] };
        var file = ProjectCreationService.Create(root.FullName, new("Silent", 64, 48, new(24))
        {
            Sequence = new() { Tracks = [track] }, Export = new(EncodeMode: HardwareMode.Cpu)
        });
        file = AssetCatalog.Import(file, audio.Path, out var asset, null, default);
        ProjectStore.Save(file);
        var path = Path.Combine(file.DirectoryPath, Assert.Single(file.Document.Timelines).Path);
        var legacy = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        legacy["MasterId"] = asset.Id;
        File.WriteAllText(path, legacy.ToJsonString());
        File.Delete(AssetCatalog.Resolve(file, asset));

        var reopened = ProjectStore.Open(file.Path);
        Assert.Equal(asset.Id, Assert.Single(reopened.Document.Assets).Id);
        using var preview = await FramePipeline.LoadAsync(reopened, default);
        Assert.False(preview.Mix.HasAudio);
        Assert.Equal(.25, preview.Duration);
        var output = Path.Combine(root.FullName, "silent.mp4");
        await VideoExport.RunAsync(reopened, output, default);
        using var probe = await ExportTools.ProbeAsync(output);
        var video = Assert.Single(probe.RootElement.GetProperty("streams").EnumerateArray());
        Assert.Equal("video", video.GetProperty("codec_type").GetString());
        Assert.Equal("6", video.GetProperty("nb_frames").GetString());

        var controller = new MusicController(Guid.NewGuid(), "Input") { AssetId = asset.Id };
        var driver = new PropertyDriver(Guid.NewGuid(), DriverOperation.Replace)
        {
            ControllerId = controller.Id, Output = nameof(MusicOutput.Rms)
        };
        var driven = shape with { Drivers = new() { ["Opacity"] = [driver] } };
        var sequence = new TimelineSequence
        {
            Tracks = [track with { Clips = [driven] }], Controllers = [controller]
        };
        var bound = reopened with { Document = reopened.Document with { Sequence = sequence } };
        var blocked = Path.Combine(root.FullName, "bound.mp4");
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => VideoExport.RunAsync(bound, blocked, default));
        Assert.Contains(asset.Path, error.Message);
        Assert.False(File.Exists(blocked));
    }

    [Fact]
    public async Task TwoQueuedDesignsRenderDifferentOriginalPixelsEvenAfterRemovalAndCollection()
    {
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/Mixed/Poster.png");
        var path = Path.Combine(root.FullName, image.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        WriteImage(path, SKColors.Red);
        var clip = new Clip(Guid.NewGuid(), "Poster", ClipKind.Image, 0, 1) { AssetId = image.Id };
        var file = Project(ProjectDocument.CreateDefault("Show") with { Assets = [image] }, clip);
        var versions = new ProjectVersions(file);
        var saved = await versions.SaveAsync("accepted");
        WriteImage(path, SKColors.Blue);
        using var current = await VersionExport.FreezeAsync(file, false);
        using var old = await VersionExport.FreezeAsync(file, false, saved.Id);
        Assert.Contains(path, current.Inputs);
        Assert.Contains(path, old.Inputs);
        Assert.NotEqual(current.File.DirectoryPath, old.File.DirectoryPath);
        File.Delete(path);
        versions.Release("accepted");
        Assert.Equal(1, versions.Collect().Versions);
        Assert.Equal(SKColors.Blue, await CenterAsync(current.File));
        Assert.Equal(SKColors.Red, await CenterAsync(old.File));
    }

    [Fact]
    public async Task WaitingWorkerExportsTheCapturedPixelsAndCancellingItsNeighbourDoesNotLeakFiles()
    {
        var image = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/Mixed/Poster.png");
        var path = Path.Combine(root.FullName, image.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        WriteImage(path, SKColors.Red);
        var clip = new Clip(Guid.NewGuid(), "Poster", ClipKind.Image, 0, .5) { AssetId = image.Id };
        var file = Project(ProjectDocument.CreateDefault("Show") with
        {
            Assets = [image], Export = new(EncodeMode: HardwareMode.Cpu)
        }, clip);
        var tasks = new StudioTaskService { MaximumConcurrentTasks = 1 };
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = tasks.Submit(new StudioTask("Busy", _ => release.Task));
        var output = Path.Combine(root.FullName, "first.mp4");
        var cancelled = Path.Combine(root.FullName, "cancelled.mp4");
        try
        {
            using var first = await VersionExport.FreezeAsync(file, false);
            using var second = await VersionExport.FreezeAsync(file, false);
            var queued = tasks.Submit(VideoExport.CreateTask(first, output, false, false));
            var neighbour = tasks.Submit(VideoExport.CreateTask(second, cancelled, false, false));
            Assert.Equal(StudioTaskState.Queued, queued.Snapshot.State);
            Assert.Equal(StudioTaskState.Queued, neighbour.Snapshot.State);
            Assert.True(neighbour.RequestCancel());
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => neighbour.Completion);
            WriteImage(path, SKColors.Blue);
            File.Delete(path);
            release.SetResult();
            await queued.Completion.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(StudioTaskState.Succeeded, queued.Snapshot.State);
            using var result = await VideoSource.OpenAsync(output, mode: HardwareMode.Cpu);
            var frame = await result.GetFrameAsync(.2);
            var center = (8 * 32 + 16) * 4;
            Assert.InRange(frame.Bgra[center + 2], (byte)220, byte.MaxValue);
            Assert.InRange(frame.Bgra[center], byte.MinValue, (byte)20);
            var versions = new ProjectVersions(file);
            var saved = await versions.RetainOutputAsync(first);
            using var replay = await versions.OpenAsync(saved.Id);
            Assert.Equal(SKColors.Red, await CenterAsync(replay.File));
        }
        finally
        {
            release.TrySetResult();
            await blocker.Completion;
        }
        Assert.False(File.Exists(cancelled));
        Assert.Empty(Directory.GetDirectories(Path.Combine(root.FullName, "versions", "queue")));
    }

    [Fact]
    public async Task FrozenOutputCannotReplaceProjectMediaAndDamagedJobsLeaveExistingOutputsAlone()
    {
        var clip = new Clip(Guid.NewGuid(), "Background", ClipKind.Shape, 0, 1) { Shape = new() };
        var unused = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, "Assets/Mixed/Recorded.mp4");
        var file = Project(ProjectDocument.CreateDefault("Show") with { Assets = [unused] }, clip);
        var target = Path.Combine(root.FullName, unused.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllText(target, "recording");
        await Assert.ThrowsAsync<InvalidDataException>(() => VideoExport.RunAsync(file, target, default, overwrite: true));
        Assert.Equal("recording", File.ReadAllText(target));
        var other = Path.Combine(root.FullName, "output.mp4");
        File.WriteAllText(other, "approved");
        using var damaged = await VersionExport.FreezeAsync(file, false);
        File.Delete(Path.Combine(damaged.File.DirectoryPath, damaged.File.Document.Timelines[0].Path));
        var task = new StudioTaskService().Submit(VideoExport.CreateTask(damaged, other, false, true));
        await Assert.ThrowsAsync<InvalidDataException>(() => task.Completion);
        Assert.Equal("approved", File.ReadAllText(other));
        Assert.Empty(root.GetDirectories(".nanovideo-*"));
    }

    [Fact]
    public async Task StoredScriptsAreReadableButCannotInheritOrSilentlyRegainTrust()
    {
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 1) { Text = new("Original") };
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", "public class Helper { }", [])
        {
            Path = "Assets/Helpers/Helper.cs"
        };
        var scripted = Project(ProjectDocument.CreateDefault("Show") with { Scripts = [script] }, clip);
        var store = new ProjectVersions(scripted);
        var old = await store.SaveAsync("scripted");
        var data = await store.ReadAsync(old.Id);
        Assert.Equal(script.Source, Assert.Single(data.Scripts).Source);
        await Assert.ThrowsAsync<InvalidOperationException>(() => VersionExport.FreezeAsync(scripted, false));
        var clean = scripted with { Document = scripted.Document with { Scripts = [] } };
        await Assert.ThrowsAsync<InvalidOperationException>(() => VersionExport.FreezeAsync(clean, false, old.Id));
        Assert.Empty(Directory.GetDirectories(Path.Combine(root.FullName, "versions", "queue")));
        using var approved = await VersionExport.FreezeAsync(clean, true, old.Id);
        Assert.Equal(old.Id, approved.VersionId);
        await Assert.ThrowsAsync<InvalidOperationException>(() => FramePipeline.LoadAsync(approved.File, default));
        using var current = await VersionExport.FreezeAsync(clean, false);
        Assert.Empty(current.File.Document.Scripts);
    }

    private ProjectFile Project(ProjectDocument source, Clip clip)
    {
        var timeline = new TimelineDocument(Guid.NewGuid(), "Master", "Assets/Mixed/Master.nvtimeline", 32, 16, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] }
        };
        var document = source with
        {
            Width = timeline.Width, Height = timeline.Height, FrameRate = timeline.FrameRate, TimelineId = timeline.Id,
            TimelineName = timeline.Name, Timelines = [timeline], Sequence = timeline.Sequence
        };
        return new(Path.Combine(root.FullName, "Show.nvproj"), document);
    }

    private static void WriteImage(string path, SKColor color)
    {
        using var bitmap = new SKBitmap(32, 16);
        bitmap.Erase(color);
        using var image = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var output = File.Create(path);
        image.SaveTo(output);
    }

    private static async Task<SKColor> CenterAsync(ProjectFile file)
    {
        using var pipeline = await FramePipeline.LoadAsync(file, default);
        var render = await pipeline.EvaluateAsync(new(0, file.Document.FrameRate), default);
        using var bitmap = new SKBitmap(32, 16);
        using var canvas = new SKCanvas(bitmap);
        render(canvas);
        return bitmap.GetPixel(16, 8);
    }

    public void Dispose() => root.Delete(recursive: true);
}
