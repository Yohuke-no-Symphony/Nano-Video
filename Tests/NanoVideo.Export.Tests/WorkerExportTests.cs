using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Export.Worker;
using NanoVideo.Graph;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using NanoVideo.Core.Graph;
using NanoVideo.Scripting;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class WorkerExportTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-worker-");

    [Fact]
    public async Task ExportTaskReportsEncoderAndDisablesCancellationBeforeMovingTheFile()
    {
        var tasks = new StudioTaskService();
        var target = Path.Combine(root.FullName, "export.mp4");
        var updates = new System.Collections.Concurrent.ConcurrentQueue<StudioTaskSnapshot>();
        var rejected = false;
        tasks.Changed += (_, _) =>
        {
            var snapshot = tasks.GetSnapshots().Single();
            updates.Enqueue(snapshot);
            if (snapshot.State == StudioTaskState.Committing && !File.Exists(target))
            {
                rejected = !tasks.RequestCancel(snapshot.Id);
            }
        };
        using var frozen = await VersionExport.FreezeAsync(Create(), false);
        var handle = tasks.Submit(VideoExport.CreateTask(frozen, target, trusted: false, overwrite: false));
        await handle.Completion.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.True(rejected);
        Assert.Contains(updates, item => item.Progress.Stage == "ExportingVideo" && item.Progress.Fraction is >= 0 and < 1);
        Assert.Contains("libx264", handle.Snapshot.Progress.Detail);
        Assert.Equal(StudioTaskState.Succeeded, handle.Snapshot.State);
        Assert.Equal(1, handle.Snapshot.Progress.Fraction);
        using var result = await ExportTools.ProbeAsync(target);
        Assert.Equal("30", result.RootElement.GetProperty("streams")[0].GetProperty("nb_frames").GetString());
    }

    [Fact]
    public async Task CancellingTaskDuringEncodingPreservesOriginalAndCleansUpBeforeCompletion()
    {
        var tasks = new StudioTaskService();
        var target = Path.Combine(root.FullName, "cancel-existing.mp4");
        await File.WriteAllTextAsync(target, "original");
        tasks.Changed += (_, _) =>
        {
            if (tasks.GetSnapshots().Single() is { CanCancel: true, Progress.Detail: not null } active)
            {
                tasks.RequestCancel(active.Id);
            }
        };
        using var frozen = await VersionExport.FreezeAsync(Create(), false);
        var handle = tasks.Submit(VideoExport.CreateTask(frozen, target, trusted: false, overwrite: true));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => handle.Completion);
        Assert.Equal(StudioTaskState.Cancelled, handle.Snapshot.State);
        Assert.Equal("original", await File.ReadAllTextAsync(target));
        Assert.Empty(root.GetDirectories(".nanovideo-*"));
    }

    [Fact]
    public async Task ExportsUnsavedTimelineWithoutSourceVideo()
    {
        var file = TimelineFiles.Prepare(Create());
        var target = Path.Combine(root.FullName, "快照.mp4");
        var edited = file with { Document = file.Document with { Range = new(.25, .75) } };
        var reports = new List<ExportEvent>();
        await VideoExport.RunAsync(edited, target, default, diagnostic: reports.Add);
        Assert.Contains(reports, item => item.Kind == ExportEventKind.Encoder && item.Backend == "libx264");
        Assert.DoesNotContain(reports, item => item.Kind == ExportEventKind.Decoder);
        using var result = await ExportTools.ProbeAsync(target);
        Assert.Equal("15", result.RootElement.GetProperty("streams")[0].GetProperty("nb_frames").GetString());
        Assert.False(File.Exists(file.Path));
        Assert.Empty(root.GetDirectories(".nanovideo-*"));
    }

    [Fact]
    public async Task RefusesUnsavedCodeAndKeepsExistingDestination()
    {
        var file = Create();
        var edited = file with { Document = file.Document with { Graph = new([NodeCatalog.Create("Code", 0, 0)], []) } };
        var target = Path.Combine(root.FullName, "existing.mp4");
        await File.WriteAllTextAsync(target, "existing");
        await Assert.ThrowsAsync<InvalidOperationException>(() => VideoExport.RunAsync(edited, target, default, overwrite: true));
        Assert.Equal("existing", await File.ReadAllTextAsync(target));
        Assert.Empty(root.GetDirectories(".nanovideo-*"));
    }

    [Fact]
    public async Task CancellationLeavesNoOutputOrStagingDirectory()
    {
        using var cancel = new CancellationTokenSource();
        var target = Path.Combine(root.FullName, "cancel.mp4");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            VideoExport.RunAsync(Create(), target, cancel.Token, diagnostic: _ => cancel.Cancel()));
        Assert.False(File.Exists(target));
        Assert.Empty(root.GetDirectories(".nanovideo-*"));
    }

    [Fact]
    public async Task DoesNotOverwriteConcurrentEdits()
    {
        var target = Path.Combine(root.FullName, "existing.mp4");
        await File.WriteAllTextAsync(target, "existing");
        await Assert.ThrowsAsync<IOException>(() => VideoExport.RunAsync(Create(), target, default, overwrite: true,
            diagnostic: _ => File.WriteAllText(target, "new content")));
        Assert.Equal("new content", await File.ReadAllTextAsync(target));
        Assert.Empty(root.GetDirectories(".nanovideo-*"));
    }

    [Fact]
    public async Task PreviewAndWorkerUseIndependentDecodersForTheSameMaterial()
    {
        var source = Path.Combine(root.FullName, "彩色片段.mp4");
        await ExportTools.RunAsync("ffmpeg", "-v", "error", "-f", "lavfi", "-i",
            "color=red:size=320x180:duration=1:rate=30,drawbox=color=blue:t=fill:enable='gte(t,0.5)'",
            "-c:v", "libx264", "-pix_fmt", "yuv420p", source);
        var asset = new ProjectAsset(Guid.NewGuid(), AssetKind.Video, source, true);
        var clip = new Clip(Guid.NewGuid(), "原片", ClipKind.Video, 0, 1) { AssetId = asset.Id, IncludeAudio = false };
        var track = new Track(Guid.NewGuid(), "视频", TrackKind.Standard) { Clips = [clip] };
        var strict = OperatingSystem.IsMacOS() && Environment.GetEnvironmentVariable("NANOVIDEO_TEST_VIDEOTOOLBOX") == "1";
        var file = new ProjectFile(Path.Combine(root.FullName, "原片.nvproj"), new("原片", 320, 180, new(30))
        {
            Assets = [asset],
            Sequence = new() { Tracks = [track] },
            Export = new(DecodeMode: strict ? HardwareMode.Gpu : HardwareMode.Auto, EncodeMode: HardwareMode.Cpu)
        });
        var backends = new List<string>();
        using var preview = await FramePipeline.LoadAsync(file, default, decodeMode: HardwareMode.Cpu,
            decoderSelected: (_, name, _) => backends.Add(name));
        using var bitmap = new SKBitmap(320, 180);
        using var canvas = new SKCanvas(bitmap);
        var draw = await preview.EvaluateAsync(new(21, file.Document.FrameRate), default);
        draw(canvas);
        var reference = bitmap.GetPixel(160, 90);
        Assert.True(reference.Blue > 220);
        Assert.Equal("CPU", Assert.Single(backends));
        var target = Path.Combine(root.FullName, "成片.mp4");
        var messages = new List<ExportEvent>();
        await VideoExport.RunAsync(file, target, default, diagnostic: messages.Add);
        var decoder = Assert.Single(messages, value => value.Kind == ExportEventKind.Decoder);
        if (strict)
        {
            Assert.Equal("VideoToolbox", decoder.Backend);
        }
        Assert.Equal("libx264", Assert.Single(messages, value => value.Kind == ExportEventKind.Encoder).Backend);
        using var result = await VideoSource.OpenAsync(target, mode: HardwareMode.Cpu);
        var frame = await result.GetFrameAsync(.7);
        Assert.InRange(Math.Abs(reference.Blue - frame.Bgra[(90 * 320 + 160) * 4]), 0, 15);
    }

    [Fact]
    public async Task TrustedScriptAndTransitionUseBundledWorkers()
    {
        var draw = NodeCatalog.Create("Draw", 0, 0) with { Source = ScriptLanguage.DefaultSource("Draw") };
        var output = Subgraphs.Port(false, "输出", "Layer", 320, 0);
        var graph = new NodeGraph([draw, output], [new(draw.Id, "layer", output.Id, "value")]);
        var asset = new GraphAsset(Guid.NewGuid(), "脚本", graph) { Kind = GraphKind.Generator };
        var first = new Clip(Guid.NewGuid(), "脚本", ClipKind.Effect, 0, .5) { Generator = new(Guid.NewGuid(), asset.Id) };
        var second = new Clip(Guid.NewGuid(), "形状", ClipKind.Shape, .25, .5) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "合成", TrackKind.Standard)
        {
            Clips = [first, second],
            Transitions = [new(Guid.NewGuid(), first.Id, second.Id, .25, new(Guid.NewGuid(), TransitionPresets.All[0].Id))]
        };
        var document = new ProjectDocument("带脚本的转场", 320, 180, new(24))
        {
            Graphs = [asset], Sequence = new() { Tracks = [track] }, Export = new(EncodeMode: HardwareMode.Cpu)
        };
        var file = ProjectCreationService.Create(root.FullName, document);
        var target = Path.Combine(root.FullName, "脚本.mp4");
        await VideoExport.RunAsync(ProjectStore.Open(file.Path), target, default, trusted: true);
        using var result = await ExportTools.ProbeAsync(target);
        Assert.Equal("18", result.RootElement.GetProperty("streams")[0].GetProperty("nb_frames").GetString());
    }

    private ProjectFile Create()
    {
        var clip = new Clip(Guid.NewGuid(), "背景", ClipKind.Shape, 0, 1) { Shape = new() };
        var track = new Track(Guid.NewGuid(), "图层", TrackKind.Standard) { Clips = [clip] };
        return new(Path.Combine(root.FullName, "未保存.nvproj"), new("测试", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [track] },
            Export = new(DecodeMode: HardwareMode.Gpu, EncodeMode: HardwareMode.Cpu)
        });
    }

    public void Dispose() => root.Delete(true);
}
