using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Application.Tasks;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Export.Worker;
using NanoVideo.Graph;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using NanoVideo.Scripting;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class AssetPackageExportTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-effect-portable-");

    [Fact]
    public async Task TwoWorksSharingOneTitleRetainSeparateInstancesAndThePortraitKeepsLocalOverrides()
    {
        var source = await NightVoyage.CreateAsync(root.FullName, "Source", includeCode: true);
        var original = source.Document;
        var stars = original.Sequence.Tracks.SelectMany(track => track.Clips).Single(item => item.Components.Length > 0);
        var entry = EffectGraphs.Create(GraphKind.Filter, "Reusable");
        var plan = LayerEffectBuilder.Extract(original, stars.Id, entry, LayerEffectSelection.From(stars));
        var path = Path.Combine(root.FullName, "Reusable.nvpackage");
        var manifest = AssetPackage.Export(source with { Document = plan.Apply(false) }, [entry.Id], path);
        Assert.DoesNotContain(manifest.Files, item => item.Path.EndsWith("Chapters.cs"));
        var target = await NightVoyage.CreateAsync(root.FullName, "Independent", includeCode: true);
        var before = target.Document;
        var primary = before.TimelineId;
        var portrait = before.Timelines.Single(item => item.Variant != null);
        var second = before.Timelines.Single(item => item.Id != primary && item.Variant == null &&
            item.Sequence.Tracks.SelectMany(t => t.Clips).Any(c => c.Kind == ClipKind.Audio));
        var clip = Title(before.Sequence);
        var intro = before.Timelines.Single(item => item.Id == clip.CompositionId);
        var unchanged = JsonSerializer.Serialize(intro);
        var wideBeforeImport = await Frame(target);
        var tallBeforeImport = await Frame(target with { Document = TimelineFiles.Select(before, portrait.Id) });
        Directory.Delete(source.DirectoryPath, true);
        var review = AssetPackage.Open(path).Review(target);
        using var import = review.Prepare(review.Items.ToDictionary(item => item.Id, _ => AssetImportAction.Copy));
        var saved = import.Commit();
        File.Delete(path);
        var reopened = ProjectStore.Open(saved.Path);
        var document = reopened.Document;
        var graph = document.Graphs.Single(item => item.Id == import.ImportedAssets[entry.Id]);
        var component = Assert.Single(graph.Definition!.Components);
        var scripts = ProjectScripts.Compile(document.Scripts);
        Assert.True(scripts.Success, scripts.Message);
        Assert.Contains(component.ScriptId, scripts.Components.Keys);
        var music = graph.Definition.Ports.Single(port => port.Kind == LayerEffectPortKind.Music);
        var strength = graph.Definition.Ports.Single(port => port.Target.Property == "gain");
        var instance = LayerEffectApplication.Create(document, graph);
        Assert.Equal(document.Sequence.Controllers.Single().Id, instance.Bindings[music.Id.ToString("N")]);
        Assert.NotEqual(original.Sequence.Controllers.Single().Id, instance.Bindings[music.Id.ToString("N")]);
        document = document with { Sequence = LayerEffectApplication.Attach(document, clip.Id, instance) };
        var linked = ProjectStore.Persist(reopened with { Document = document });
        var changes = await CompositionVariants.CheckAsync(linked, portrait.Id);
        Assert.Empty(changes.Conflicts);
        var merged = await CompositionVariants.ApplyAsync(linked, changes);
        var vertical = TimelineFiles.Select(merged, portrait.Id);
        var local = Title(vertical.Sequence);
        var branch = Assert.Single(local.Effects);
        Assert.NotEqual(instance.Id, branch.Id);
        Assert.Equal(graph.Id, branch.GraphId);
        Assert.Equal(vertical.Sequence.Controllers.Single().Id, branch.Bindings[music.Id.ToString("N")]);
        Assert.Equal(Title(portrait.Sequence).Transform, local.Transform);
        var wideBeforeOverride = await Frame(linked);
        var tallBeforeOverride = await Frame(linked with { Document = vertical });
        vertical = EffectInputs.SetNumber(vertical, branch.Id, strength.Id, .17);
        var result = ProjectStore.Persist(linked with { Document = TimelineFiles.Select(vertical, primary) });
        var wide = ProjectStore.Open(result.Path);
        Assert.Equal(unchanged, JsonSerializer.Serialize(wide.Document.Timelines.Single(item => item.Id == intro.Id)));
        Assert.Empty(Title(wide.Document.Timelines.Single(item => item.Id == second.Id).Sequence).Effects);
        Assert.False(Title(wide.Document.Sequence).Effects.Single().Parameters.ContainsKey(strength.Id.ToString("N")));
        var stored = Title(wide.Document.Timelines.Single(item => item.Id == portrait.Id).Sequence);
        Assert.Equal(.17, stored.Effects.Single().Parameters[strength.Id.ToString("N")]);
        var tall = wide with { Document = TimelineFiles.Select(wide.Document, portrait.Id) };
        var currentWide = await Frame(wide);
        var currentTall = await Frame(tall);
        Assert.True(wideBeforeOverride.AsSpan().SequenceEqual(currentWide));
        Assert.False(tallBeforeOverride.AsSpan().SequenceEqual(currentTall));
        await ExportAsync(wide, "Wide", 1920, 1080, currentWide, wideBeforeImport);
        await ExportAsync(tall, "Portrait", 1080, 1920, currentTall, tallBeforeImport);

        static ProjectFile Sample(ProjectFile file) => file with
        {
            Document = file.Document with { Range = new(1, 1.2), Export = new(EncodeMode: HardwareMode.Cpu) }
        };

        async Task ExportAsync(ProjectFile file, string name, int width, int height, byte[] current, byte[] previous)
        {
            var offline = Sample(file);
            await Assert.ThrowsAsync<InvalidOperationException>(() => VersionExport.FreezeAsync(offline, false));
            using var snapshot = await VersionExport.FreezeAsync(offline, true);
            Assert.Equal(Title(file.Document.Sequence).Effects.Single().Parameters,
                Title(snapshot.File.Document.Sequence).Effects.Single().Parameters);
            // Lossless worker output distinguishes subtle per-instance gain changes even after video quantization.
            var png = ExportTarget.Frame(Path.Combine(root.FullName, name + ".png"), 0);
            var tasks = new StudioTaskService();
            await tasks.Submit(VideoExport.CreateTask(snapshot, png, true, false)).Completion;
            using var frame = SKBitmap.Decode(png.FullPath, new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul));
            Assert.True(current.AsSpan().SequenceEqual(frame.Bytes), $"Worker frame did not match {name}");
            var output = Path.Combine(root.FullName, name + ".mp4");
            await tasks.Submit(VideoExport.CreateTask(snapshot, output, true, false)).Completion;
            using var probe = await ExportTools.ProbeAsync(output);
            var video = probe.RootElement.GetProperty("streams").EnumerateArray()
                .Single(stream => stream.GetProperty("codec_type").GetString() == "video");
            Assert.Equal("6", video.GetProperty("nb_frames").GetString());
            using var decoded = await VideoSource.OpenAsync(output, mode: HardwareMode.Cpu);
            Assert.Equal((width, height), (decoded.Width, decoded.Height));
            CloserToCurrent((await decoded.GetFrameAsync(0)).Bgra, current, previous);
        }

        static void CloserToCurrent(byte[] encoded, byte[] current, byte[] previous)
        {
            // Compare only changed channels so the unchanged backdrop cannot hide a stale title.
            long currentError = 0;
            long previousError = 0;
            for (var i = 0; i < encoded.Length; i++)
            {
                if (current[i] != previous[i])
                {
                    currentError += Math.Abs(encoded[i] - current[i]);
                    previousError += Math.Abs(encoded[i] - previous[i]);
                }
            }
            Assert.True(currentError < previousError, $"Decoded differences: current={currentError}, previous={previousError}");
        }

        static Clip Title(TimelineSequence sequence) =>
            sequence.Tracks.SelectMany(track => track.Clips).Single(item => item.Kind == ClipKind.Composition);

        static async Task<byte[]> Frame(ProjectFile file)
        {
            using var pipeline = await FramePipeline.LoadAsync(Sample(file), default, true);
            var draw = await pipeline.EvaluateAsync(new(0, file.Document.FrameRate), default);
            using var bitmap = new SKBitmap(file.Document.Width, file.Document.Height, SKColorType.Bgra8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(bitmap);
            draw(canvas);
            return bitmap.Bytes;
        }
    }

    [Fact]
    public async Task TwoFrozenImportsKeepTheirOwnTextureAndShaderAfterChangingBothFiles()
    {
        var sourceDir = root.CreateSubdirectory("Source");
        var imagePath = Path.Combine(sourceDir.CreateSubdirectory("Assets").FullName, "Mask.png");
        Image(imagePath, SKColors.Red);
        var texture = new ProjectAsset(Guid.NewGuid(), AssetKind.Image, "Assets/Mask.png");
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid())
        {
            Textures = new() { ["pattern"] = texture.Id }
        };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty) { Material = new(material.Id) };
        var entry = EffectGraphs.Create(GraphKind.Filter, "Pattern") with
        {
            Definition = new(Guid.NewGuid()) { Effects = [effect] }
        };
        var shader = new ScriptAsset(material.ShaderId, "Shader", "Pattern", """
            Texture2D<float4> pattern;
            float4 PSMain() : SV_Target { return pattern.Load(int3(4, 4, 0)); }
            """, []) { Path = "Assets/Pattern.hlsl" };
        var source = new ProjectFile(Path.Combine(sourceDir.FullName, "Source.nvproj"), ProjectDocument.CreateDefault("Source") with
        {
            Assets = [texture], Graphs = [entry], Scripts = [shader],
            Resources = [new(material.Id, "Assets/Pattern.nvmat", JsonSerializer.Serialize(material))]
        });
        var path = Path.Combine(root.FullName, "Portable.nvpackage");
        AssetPackage.Export(source, [entry.Id], path);
        sourceDir.Delete(true);
        var clip = new Clip(Guid.NewGuid(), "Shape", ClipKind.Shape, 0, .2) { Shape = new() };
        var target = ProjectCreationService.Create(root.FullName, new ProjectDocument("Target", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] },
            Export = new(EncodeMode: HardwareMode.Cpu)
        });
        var review = AssetPackage.Open(path).Review(target);
        using var plan = review.Prepare(review.Items.ToDictionary(item => item.Id, item => item.Suggested));
        var file = plan.Commit();
        var graph = Assert.Single(file.Document.Graphs);
        var instance = LayerEffectApplication.Create(file.Document, graph);
        file = ProjectStore.Persist(file with
        {
            Document = file.Document with { Sequence = LayerEffectApplication.Attach(file.Document, clip.Id, instance) }
        });
        var image = AssetCatalog.Resolve(file, file.Document.Assets.Single());
        using var first = await VersionExport.FreezeAsync(file, true);
        Image(image, SKColors.Blue);
        var modified = file.Document.Scripts.Single();
        modified = modified with { Source = modified.Source.Replace("pattern.Load(int3(4, 4, 0))", "pattern.Load(int3(4, 4, 0)).gbra") };
        file = ProjectStore.Persist(file with { Document = file.Document with { Scripts = [modified] } });
        using var second = await VersionExport.FreezeAsync(file, true);
        Assert.NotEqual(first.File.Document.Scripts[0].Source, second.File.Document.Scripts[0].Source);
        Assert.NotEqual(File.ReadAllBytes(AssetCatalog.Resolve(first.File, first.File.Document.Assets.Single())),
            File.ReadAllBytes(AssetCatalog.Resolve(second.File, second.File.Document.Assets.Single())));
        File.Delete(image);
        File.Delete(AssetDisk.Resolve(file.DirectoryPath, modified.Path!));
        var tasks = new StudioTaskService { MaximumConcurrentTasks = 1 };
        foreach (var (snapshot, output) in new[] { (first, "First.mp4"), (second, "Second.mp4") })
        {
            var movie = Path.Combine(root.FullName, output);
            await tasks.Submit(VideoExport.CreateTask(snapshot, movie, true, false)).Completion.WaitAsync(TimeSpan.FromSeconds(45));
            using var decoded = await VideoSource.OpenAsync(movie, mode: HardwareMode.Cpu);
            var frame = await decoded.GetFrameAsync(.1);
            const int CENTER = (32 * 64 + 32) * 4;
            Assert.InRange(frame.Bgra[CENTER + (snapshot == first ? 2 : 1)], (byte)200, byte.MaxValue);
            Assert.InRange(frame.Bgra[CENTER + (snapshot == first ? 1 : 2)], byte.MinValue, (byte)40);
            Assert.InRange(frame.Bgra[CENTER], byte.MinValue, (byte)40);
        }
    }

    private static void Image(string path, SKColor color)
    {
        using var bitmap = new SKBitmap(16, 16);
        bitmap.Erase(color);
        using var image = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        using var output = File.Create(path);
        image.SaveTo(output);
    }

    public void Dispose() => root.Delete(true);
}
