using System.Text.Json.Nodes;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Media;
using NanoVideo.Media.Tests;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class VersionExportTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nanovideo-version-export-");

    [Fact]
    public async Task RuntimePrecompileUsesOnlyTrustedCapturedSourcesAndKeepsCompileErrors()
    {
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", "public class Helper { }", [])
        {
            Path = "Assets/Helper.cs"
        };
        var file = Project(ProjectDocument.CreateDefault("Show") with { Scripts = [script] },
            new Clip(Guid.NewGuid(), "Card", ClipKind.Shape, 0, 1) { Shape = new() });
        await Assert.ThrowsAsync<InvalidOperationException>(() => VersionExport.FreezeAsync(file, false));
        Assert.False(Directory.Exists(Path.Combine(root.FullName, "Caches", "ScriptAssemblies")));
        using var cold = await VersionExport.FreezeAsync(file, true);
        Assert.True(cold.FreezeProfile.RuntimeOverlapped);
        Assert.False(cold.Preparation.ScriptCacheHit);
        using var warm = await VersionExport.FreezeAsync(file, true);
        Assert.True(warm.Preparation.ScriptCacheHit);
        var invalid = script with { Source = "public class Helper { public int Run() => Missing(); }" };
        var edited = file with { Document = file.Document with { Scripts = [invalid] } };
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => VersionExport.FreezeAsync(edited, true));
        Assert.Contains("CS0103", error.Message);
        Assert.Equal(script.Source, File.ReadAllText(Path.Combine(cold.File.DirectoryPath, script.Path)));
        Assert.Equal(2, Directory.GetDirectories(Path.Combine(root.FullName, "versions", "queue")).Length);
        cold.Verify();
        warm.Verify();
    }

    [Fact]
    public async Task FrozenRuntimeContainsOnlyUsedAssemblyDefinitionsReferencesAndBinaryInputs()
    {
        var runtime = new ProjectResource(Guid.NewGuid(), "Assets/Library/Shared.asmdef",
            """{"name":"Shared","precompiledReferences":["Runtime.dll"]}""");
        var alias = new ProjectResource(Guid.NewGuid(), "Assets/Runtime/Shared.asmref", $$"""{"reference":"GUID:{{runtime.Id:N}}"}""");
        var binary = new ProjectResource(Guid.NewGuid(), "Assets/Runtime.dll");
        var editor = new ProjectResource(Guid.NewGuid(), "Assets/Tools/Tools.asmdef",
            """{"name":"Tools","includePlatforms":["Editor"],"precompiledReferences":["Tools.dll"]}""");
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "Helper", "public class Helper {}", [])
        {
            Path = "Assets/Runtime/Helper.cs"
        };
        var tool = new ScriptAsset(Guid.NewGuid(), "Code", "Tool", "editor compile error", [])
        {
            Path = "Assets/Tools/Tool.cs"
        };
        var source = ProjectDocument.CreateDefault("Show") with
        {
            Scripts = [helper, tool],
            Resources = [runtime, alias, binary, editor, new(Guid.NewGuid(), "Assets/Tools.dll"),
                new(Guid.NewGuid(), "Assets/Unused.dll")]
        };
        var clip = new Clip(Guid.NewGuid(), "Card", ClipKind.Shape, 0, 1) { Shape = new() };
        var file = Project(source, clip);
        Directory.CreateDirectory(Path.Combine(root.FullName, "Assets"));
        File.Copy(typeof(VersionExportTests).Assembly.Location, Path.Combine(root.FullName, binary.Path));
        using var frozen = await VersionExport.FreezeAsync(file, true);
        Assert.Equal(helper.Id, Assert.Single(frozen.File.Document.Scripts).Id);
        Assert.Equal([runtime.Id, alias.Id, binary.Id], frozen.File.Document.Resources.Select(resource => resource.Id));
        Assert.False(frozen.FreezeProfile.RuntimeOverlapped);
        var original = Path.Combine(frozen.File.DirectoryPath, binary.Path);
        Assert.True(File.Exists(original));
        File.Copy(typeof(Assert).Assembly.Location, Path.Combine(root.FullName, binary.Path), overwrite: true);
        using var replaced = await VersionExport.FreezeAsync(file, true);
        Assert.False(replaced.FreezeProfile.RuntimeOverlapped);
        Assert.False(replaced.Preparation.ScriptCacheHit);
        Assert.Equal(File.ReadAllBytes(typeof(VersionExportTests).Assembly.Location), File.ReadAllBytes(original));
        Assert.Equal(File.ReadAllBytes(typeof(Assert).Assembly.Location),
            File.ReadAllBytes(Path.Combine(replaced.File.DirectoryPath, binary.Path)));
    }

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
        Assert.Equal(.25, preview.Duration.TotalSeconds);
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
    public async Task CurrentExportReimportsProcessedPixelsWhileHistoricalExportUsesItsFrozenMainOutput()
    {
        var source = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/Poster.png");
        var path = Path.Combine(root.FullName, source.Path);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        WriteImage(path, SKColors.White);
        var script = new ScriptAsset(Guid.NewGuid(), "Code", "Poster", Code(SKColors.Red), [])
        {
            Path = "Assets/Editor/Poster.cs"
        };
        var file = Project(ProjectDocument.CreateDefault("Show") with { Assets = [source], Scripts = [script] },
            new(Guid.NewGuid(), "Poster", ClipKind.Image, 0, 1) { AssetId = source.Id });
        var build = ProjectScripts.Compile([script]);
        Assert.True(build.Success, build.Message);
        var imports = await ProjectImports.PrepareAsync(file, build, true, CancellationToken.None);
        Assert.Empty(imports.Errors);
        file = file with { Document = imports.Apply(file.Document) };
        Assert.Equal(SKColors.Red, await CenterAsync(file));
        var saved = await new ProjectVersions(file).SaveAsync("accepted");
        Directory.Delete(Path.Combine(file.DirectoryPath, "Caches"), recursive: true);
        file = file with { Document = file.Document with { Scripts = [script with { Source = Code(SKColors.Blue) }] } };
        using var current = await VersionExport.FreezeAsync(file, true);
        using var historical = await VersionExport.FreezeAsync(file, false, saved.Id);
        Directory.Delete(Path.Combine(file.DirectoryPath, "Caches"), recursive: true);
        Assert.Empty(current.File.Document.Scripts);
        Assert.Equal(SKColors.Blue, await CenterAsync(current.File));
        Assert.Equal(SKColors.Red, await CenterAsync(historical.File));
        using var original = SKBitmap.Decode(path);
        Assert.Equal(SKColors.White, original.GetPixel(1, 1));

        static string Code(SKColor color)
        {
            using var bitmap = new SKBitmap(32, 16);
            bitmap.Erase(color);
            using var image = bitmap.Encode(SKEncodedImageFormat.Png, 100);
            return $$"""
                using NanoVideo.Scripting;
                [ScriptedImporter(1, "png", Id = "poster", Preprocess = true)]
                public sealed class Poster : ScriptedImporter
                {
                    public override void OnImportAsset(AssetImportContext context)
                    {
                        context.AddMedia("main", ".png", System.Convert.FromBase64String("{{Convert.ToBase64String(image.ToArray())}}"));
                        context.SetMainObject("main");
                    }
                }
                """;
        }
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
        Assert.False(approved.FreezeProfile.RuntimeOverlapped);
        Assert.Equal(old.Id, approved.VersionId);
        var cache = Path.Combine(clean.DirectoryPath, "Caches", "ScriptAssemblies");
        var dll = Assert.Single(Directory.EnumerateFiles(cache, "*.dll", SearchOption.AllDirectories));
        var snapshotCache = Path.Combine(approved.File.DirectoryPath, "Caches", "ScriptAssemblies");
        Assert.False(Directory.Exists(snapshotCache));
        await Assert.ThrowsAsync<InvalidOperationException>(() => FramePipeline.LoadAsync(approved.File, default));
        Directory.Delete(cache, recursive: true);
        using var pipeline = await FramePipeline.LoadAsync(approved.File, default, trusted: true);
        Assert.True(File.Exists(dll));
        Assert.False(Directory.Exists(snapshotCache));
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
