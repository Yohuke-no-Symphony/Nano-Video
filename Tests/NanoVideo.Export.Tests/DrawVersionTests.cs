using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Desktop.Playback;
using NanoVideo.Graph;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class DrawVersionTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-draw-dependencies-");

    [Fact]
    public async Task APersonalTemplateStillRendersItsDrawTextureAfterRemovingTheLibraryAndOriginal()
    {
        var texture = Image("only-in-code", new SKColor(220, 148, 48));
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        var shader = new ScriptAsset(material.ShaderId, "Shader", "Sample", """
            Texture2D<float4> backdrop;
            float4 PSMain() : SV_Target
            {
                return backdrop.Load(int3(0, 0, 0));
            }
            """, []) { Path = "Assets/Sample.hlsl" };
        var draw = NodeCatalog.Create("Draw", 0, 0) with
        {
            Label = "PaintCard",
            Source = $$"""
                var surface = frame.Materials.CreateInstance(Guid.Parse("{{material.Id}}"));
                surface.SetTexture("backdrop", Guid.Parse("{{texture.Id}}"));
                return new DrawCommand(0, 0, 64, 64, 0xFFFFFFFF) { Material = surface };
                """
        };
        var output = Subgraphs.Port(false, "Output", "Layer", 320, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Card", new([draw, output], [new(draw.Id, "layer", output.Id, "value")]))
        {
            Kind = GraphKind.Generator
        };
        var clip = new Clip(Guid.NewGuid(), "Card", ClipKind.Effect, 0, .2) { Generator = new(Guid.NewGuid(), graph.Id) };
        var original = ProjectCreationService.Create(root.FullName, new ProjectDocument("Original", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] },
            Assets = [texture], Scripts = [shader], Graphs = [graph],
            Export = new(EncodeMode: HardwareMode.Cpu),
            Resources = [new(material.Id, "Assets/Card.nvmat", JsonSerializer.Serialize(material))]
        });
        var expected = await Render(original);
        Assert.True(expected.Red > expected.Green && expected.Green > expected.Blue, expected.ToString());
        var catalog = new LibraryCatalog(root.FullName);
        var template = catalog.SaveTemplate("Postcard", original);
        var target = ProjectCreationService.Create(root.FullName, ProjectDocument.CreateDefault("Reflection"));
        var created = catalog.OpenTimelineTemplate(template).CreateTimeline(target);
        catalog.Delete(template);
        Directory.Delete(original.DirectoryPath, true);
        File.Delete(texture.Path);
        var project = ProjectStore.Open(created.Path);
        Assert.NotEqual(texture.Id, Assert.Single(project.Document.Assets).Id);
        Assert.Equal(expected, await Render(project));
        var final = Path.Combine(root.FullName, "copy.mp4");
        await VideoExport.RunAsync(project, final, default, trusted: true);
        var center = await Center(final);
        Assert.True(center.Red > center.Green && center.Green > center.Blue, center.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DrawOnlyResourcesSurviveFreezeAndStoredReplayWithoutPullingOtherMedia(bool declared)
    {
        var texture = Image("shared", new SKColor(204, 0, 0));
        var overlay = Image("overlay", new SKColor(0, 128, 0));
        var unrelated = Image("unrelated", SKColors.Blue);
        var unused = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid());
        var style = new TextStyleAsset(Guid.NewGuid(), new() { FontSize = 18 });
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid())
        {
            Textures = new() { ["pattern"] = texture.Id }
        };
        var include = new ProjectResource(Guid.NewGuid(), "Assets/Channel.hlsli", "static const float blue = 0.25;");
        var shader = new ScriptAsset(material.ShaderId, "Shader", "Grade", """
            #include "Channel.hlsli"
            Texture2D<float4> pattern;
            Texture2D<float4> overlay;
            float4 PSMain() : SV_Target
            {
                return float4(pattern.Load(int3(0, 0, 0)).r, overlay.Load(int3(0, 0, 0)).g, blue, 1);
            }
            """, []) { Path = "Assets/Grade.hlsl" };
        var declaration = declared ? $"// @resource {material.Id:D}" : "";
        var materialId = declared
            ? $"Guid.Parse(string.Concat(\"{material.Id.ToString("N")[..16]}\", \"{material.Id.ToString("N")[16..]}\"))"
            : $"Guid.Parse(\"{material.Id:D}\")";
        var source = $$"""
            {{declaration}}
            // frame.Materials.CreateInstance(Guid.Parse("{{unused.Id:D}}"));
            var sample = Guid.Parse("{{unused.Id:D}}");
            _ = sample;
            _ = "// @resource {{unrelated.Id:D}}";
            const string mask = "{{overlay.Id:N}}";
            var materialId = {{materialId}};
            var material = frame.Materials.CreateInstance(materialId);
            material.SetTexture("overlay", new Guid(mask));
            return new DrawCommand(0, 0, 64, 64, 0xFFFFFFFF)
            {
                Material = material, Shape = ShapeKind.Text, Content = "A", TextStyleId = StyleCatalog.Title
            };
            """;
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "StyleCatalog", $$"""
            namespace NanoVideo.ProjectScripts;
            internal static class StyleCatalog
            {
                public static System.Guid Title => System.Guid.Parse("{{style.Id:D}}");
            }
            """, []) { Path = "Assets/StyleCatalog.cs" };
        var draw = NodeCatalog.Create("Draw", 0, 0) with { Source = source, Label = "DrawTitle" };
        var other = NodeCatalog.Create("Draw", 0, 180) with
        {
            Source = $"// @resource {unrelated.Id:D}\nreturn new DrawCommand(0, 0, 1, 1, 1);", Label = "Unused"
        };
        var output = Subgraphs.Port(false, "Output", "Layer", 320, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Draw", new([draw, output, other], [new(draw.Id, "layer", output.Id, "value")]))
        {
            Kind = GraphKind.Generator
        };
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Effect, 0, .2) { Generator = new(Guid.NewGuid(), graph.Id) };
        var project = ProjectCreationService.Create(root.FullName, new ProjectDocument("Draw", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] }] },
            Assets = [texture, overlay, unrelated], Scripts = [shader, helper], Graphs = [graph],
            Export = new(EncodeMode: HardwareMode.Cpu),
            Resources =
            [
                new(style.Id, "Assets/Title.nvstyle", JsonSerializer.Serialize(style)),
                new(material.Id, "Assets/Grade.nvmat", JsonSerializer.Serialize(material)),
                new(unused.Id, "Assets/Unused.nvmat", JsonSerializer.Serialize(unused)),
                include
            ]
        });
        File.Delete(unrelated.Path);
        var preview = await Render(project);
        Assert.Equal(new SKColor(204, 128, 64), preview);
        await Assert.ThrowsAsync<InvalidOperationException>(() => VersionExport.FreezeAsync(project, false));
        using var frozen = await VersionExport.FreezeAsync(project, true);
        var document = frozen.File.Document;
        Assert.Equal(2, document.Assets.Length);
        Assert.Contains(document.Assets, a => a.Id == texture.Id);
        Assert.Contains(document.Assets, a => a.Id == overlay.Id);
        Assert.Contains(document.Resources, r => r.Id == style.Id);
        Assert.Contains(document.Resources, r => r.Id == material.Id);
        Assert.Contains(document.Resources, r => r.Id == include.Id);
        Assert.DoesNotContain(document.Resources, r => r.Id == unused.Id);
        var store = new ProjectVersions(project);
        var saved = await store.SaveAsync("review", copyLinked: true);
        File.Delete(texture.Path);
        File.Delete(overlay.Path);
        Assert.Equal(preview, await Render(frozen.File));
        using var replay = await VersionExport.FreezeAsync(project, true, saved.Id);
        Assert.Equal(preview, await Render(replay.File));
        if (!declared)
        {
            var path = Path.Combine(root.FullName, "draw.mp4");
            await VideoExport.RunAsync(project, path, default, trusted: true, versionId: saved.Id);
            var plain = new Clip(Guid.NewGuid(), "Color", ClipKind.Shape, 0, .2) { Shape = new() { Fill = (uint)preview } };
            var reference = ProjectCreationService.Create(root.FullName, new ProjectDocument("Reference", 64, 64, new(30))
            {
                Sequence = new() { Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [plain] }] },
                Export = project.Document.Export
            });
            var referencePath = Path.Combine(root.FullName, "reference.mp4");
            await VideoExport.RunAsync(reference, referencePath, default);
            var encoded = await Center(path);
            var baseline = await Center(referencePath);
            Assert.Equal(baseline, encoded);
            Assert.True(encoded.Red > encoded.Green && encoded.Green > encoded.Blue, encoded.ToString());
        }
    }

    private static async Task<SKColor> Center(string path)
    {
        using var video = await VideoSource.OpenAsync(path, mode: HardwareMode.Cpu);
        var frame = await video.GetFrameAsync(.1);
        var index = (32 * 64 + 32) * 4;
        return new(frame.Bgra[index + 2], frame.Bgra[index + 1], frame.Bgra[index]);
    }

    private ProjectAsset Image(string name, SKColor color)
    {
        var path = Path.Combine(root.FullName, name + ".png");
        using var bitmap = new SKBitmap(2, 2);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(path, data.ToArray());
        return new(Guid.NewGuid(), AssetKind.Image, path, true);
    }

    private static async Task<SKColor> Render(ProjectFile file)
    {
        using var pipeline = await FramePipeline.LoadAsync(file, default, true);
        var draw = await pipeline.EvaluateAsync(new(0, file.Document.FrameRate), default);
        using var bitmap = new SKBitmap(64, 64);
        using var canvas = new SKCanvas(bitmap);
        draw(canvas);
        return bitmap.GetPixel(32, 32);
    }

    public void Dispose() => root.Delete(true);
}
