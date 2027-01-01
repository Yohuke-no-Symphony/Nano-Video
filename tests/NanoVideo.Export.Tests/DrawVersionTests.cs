using System.Text.Json;
using NanoVideo.Application.Library;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Graph;
using NanoVideo.Core.Projects;
using NanoVideo.Core.Scripting;
using NanoVideo.Desktop.Playback;
using NanoVideo.Graph;
using NanoVideo.Media;
using NanoVideo.Pipeline;
using NanoVideo.Rendering;
using NanoVideo.Scripting;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class DrawVersionTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("nv-draw-dependencies-");

    [Fact]
    public async Task MissingDynamicStyleWarnsDuringPreviewAndStopsStrictFrameEvaluation()
    {
        var id = Guid.NewGuid();
        var key = id.ToString("N");
        var draw = NodeCatalog.Create("Draw", 0, 0) with
        {
            Label = "DynamicTitle",
            Source = $$"""
                return new DrawCommand(0, 0, 320, 180, 0xFFFFFFFF)
                {
                    Shape = ShapeKind.Text, Content = "标题",
                    TextStyleId = Guid.Parse(string.Concat("{{key[..16]}}", "{{key[16..]}}"))
                };
                """
        };
        var output = Subgraphs.Port(false, "Output", "Layer", 320, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Draw", new([draw, output], [new(draw.Id, "layer", output.Id, "value")]))
        {
            Kind = GraphKind.Generator
        };
        var clip = new Clip(Guid.NewGuid(), "Title", ClipKind.Effect, 0, .2) { Generator = new(Guid.NewGuid(), graph.Id) };
        var project = FixtureMedia.Create(root.FullName, new ProjectDocument("Draw", 320, 180, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Layer", TrackKind.Standard) { Clips = [clip] }] },
            Graphs = [graph]
        });

        async Task RenderFrame(Action<FontIssue> report)
        {
            using var pipeline = await FramePipeline.LoadAsync(project, default, true, fontIssue: report);
            var render = await pipeline.EvaluateAsync(new(0, project.Document.FrameRate), default);
            using var bitmap = new SKBitmap(320, 180);
            using var canvas = new SKCanvas(bitmap);
            render(canvas);
            Assert.Contains(bitmap.Pixels, pixel => pixel.Red > 160);
        }

        List<FontIssue> issues = [];
        await RenderFrame(issues.Add);
        var issue = Assert.Single(issues);
        Assert.True(issue.IsStyle);
        Assert.Equal(id, issue.AssetId);
        var error = await Assert.ThrowsAsync<InvalidDataException>(() =>
            RenderFrame(problem => throw new InvalidDataException(problem.Message)));
        Assert.Equal(issue.Message, error.Message);
    }

    [Fact]
    public async Task EditorToolComponentAndDrawTextureUseOneProjectThroughSaveAndWorkerExport()
    {
        var texture = Image("source", new(225, 110, 40));
        var component = new ScriptAsset(Guid.NewGuid(), "Code", "Pulse",
            ScriptLanguage.DefaultSource("Component"), []) { Path = "Assets/Pulse.cs" };
        var editor = new ScriptAsset(Guid.NewGuid(), "Code", "Chapters",
            ScriptLanguage.DefaultSource("EditorTool"), []) { Path = "Assets/Chapters.cs" };
        var shader = new ScriptAsset(Guid.NewGuid(), "Shader", "Sample", """
            #include "../Shared/Tone.hlsli"
            Texture2D<float4> image;
            float4 Paint() : SV_Target { return Tint(image.Load(int3(0, 0, 0))); }
            """, []) { Path = "Assets/Materials/Sample.hlsl" };
        var header = new ProjectResource(Guid.NewGuid(), "Assets/Shared/Tone.hlsli", """
            #ifdef ORIGINAL
            float4 Tint(float4 value) { return value; }
            #endif
            """);
        var material = new MaterialAsset(Guid.NewGuid(), shader.Id)
        {
            Textures = new() { ["image"] = texture.Id },
            Keywords = ["ORIGINAL"],
            Passes = [new(shader.Id) { PixelEntry = "Paint" }, new(shader.Id) { PixelEntry = "Unavailable", EnabledBy = "OFF" }]
        };
        var draw = NodeCatalog.Create("Draw", 0, 0) with
        {
            Label = "Card",
            Source = $$"""
                var material = frame.Materials.CreateInstance(Guid.Parse("{{material.Id}}"));
                return new DrawCommand(0, 0, 64, 64, 0xFFFFFFFF) { Material = material };
                """
        };
        var output = Subgraphs.Port(false, "Output", "Layer", 320, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Motion", new([draw, output], [new(draw.Id, "layer", output.Id, "value")]))
        {
            Kind = GraphKind.Generator
        };
        var clip = new Clip(Guid.NewGuid(), "Card", ClipKind.Effect, 0, .4)
        {
            Generator = new(Guid.NewGuid(), graph.Id),
            Components = [new(Guid.NewGuid(), component.Id) { Parameters = new() { ["gain"] = 2, ["energy"] = .25 } }]
        };
        var file = FixtureMedia.Create(root.FullName, new ProjectDocument("Studio", 64, 64, new(30))
        {
            Range = new(0, .4), Assets = [texture], Scripts = [component, editor, shader], Graphs = [graph],
            Export = new(EncodeMode: HardwareMode.Cpu),
            Resources = [header, new(material.Id, "Assets/Materials/Card.nvmat", JsonSerializer.Serialize(material))],
            Sequence = new()
            {
                Markers = [new(Guid.NewGuid(), "Title", 0, MarkerKind.Chapter)],
                Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }]
            }
        });
        var snapshot = EditorSnapshot.From(file.Document, 1);
        await using var worker = new ScriptWorkerClient();
        worker.SetProject(file.Document.Scripts);
        var proposal = await worker.PlanAsync(editor.Id, snapshot, new(), TimeSpan.FromSeconds(10), true);
        Assert.True(proposal.Success, string.Join(", ", proposal.Diagnostics.Select(issue => issue.Message)));
        var plan = EditorToolPlan.Preview(file.Document, 1, Assert.IsType<EditorChangeSet>(proposal.Changes));
        file = ProjectStore.Persist(file with { Document = plan.Apply(file.Document, 1) });
        var reopened = ProjectStore.Open(file.Path);
        Assert.Equal("Title", reopened.Document.Sequence.Tracks[0].Clips[0].Text?.Content);
        await Assert.ThrowsAsync<InvalidOperationException>(() => FramePipeline.LoadAsync(reopened, default));
        using (var pipeline = await FramePipeline.LoadAsync(reopened, default, true))
        {
            var frame = await pipeline.EvaluatePreviewAsync(new(3, reopened.Document.FrameRate), default, new(1));
            using var bitmap = new SKBitmap(64, 64);
            using var canvas = new SKCanvas(bitmap);
            frame(canvas);
            var actual = bitmap.GetPixel(32, 32);
            Assert.True(actual.Red > actual.Green && actual.Green > actual.Blue, actual.ToString());
            Assert.True(pipeline.HasPropertyResults);
            var trace = pipeline.PropertyInputs(reopened.Document).LatestEvaluation!;
            Assert.Equal(new PropertyValue(1.5, 1.5), trace.Read(clip.Components[0].Id, "scale"));
        }
        var target = Path.Combine(root.FullName, "studio.mp4");
        await VideoExport.RunAsync(reopened, target, default, trusted: true);
        var pixel = await Center(target);
        Assert.True(pixel.Red > pixel.Green && pixel.Green > pixel.Blue, pixel.ToString());
    }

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
        var original = FixtureMedia.Create(root.FullName, new ProjectDocument("Original", 64, 64, new(30))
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
        var target = FixtureMedia.Create(root.FullName, ProjectDocument.CreateDefault("Reflection"));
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
        var project = FixtureMedia.Create(root.FullName, new ProjectDocument("Draw", 64, 64, new(30))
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
        File.Delete(FixtureMedia.Resolve(project, unrelated));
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
        var saved = await store.SaveAsync("review");
        File.Delete(FixtureMedia.Resolve(project, texture));
        File.Delete(FixtureMedia.Resolve(project, overlay));
        Assert.Equal(preview, await Render(frozen.File));
        using var replay = await VersionExport.FreezeAsync(project, true, saved.Id);
        Assert.Equal(preview, await Render(replay.File));
        if (!declared)
        {
            var path = Path.Combine(root.FullName, "draw.mp4");
            await VideoExport.RunAsync(project, path, default, trusted: true, versionId: saved.Id);
            var plain = new Clip(Guid.NewGuid(), "Color", ClipKind.Shape, 0, .2) { Shape = new() { Fill = (uint)preview } };
            var reference = FixtureMedia.Create(root.FullName, new ProjectDocument("Reference", 64, 64, new(30))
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

    [Fact]
    public async Task SettingsDrivePreviewAndFrozenExportWithTheirOriginalAsset()
    {
        var image = Image("preset", SKColors.White);
        var helper = new ScriptAsset(Guid.NewGuid(), "Code", "Palette", """
            using NanoVideo.Scripting;
            using NanoVideo.Core.Assets;
            using NanoVideo.Core.Projects;
            namespace NanoVideo.ProjectScripts;
            [ProjectSettings("Demo/Style", Id = "demo.style")]
            public sealed class Palette
            {
                [Input("red", "Red")] public bool Red { get; set; }
                [Input("image", "Image")] public AssetRef<ProjectAsset> Image { get; set; }
            }
            """, []) { Path = "Assets/Palette.cs" };
        var draw = NodeCatalog.Create("Draw", 0, 0) with
        {
            Label = "Tint",
            Source = """
                var palette = NanoVideo.Scripting.SettingsAccess.GetSettings<Palette>(frame);
                return new DrawCommand(0, 0, 64, 64, palette.Red ? 0xFFFF0000u : 0xFF0000FFu);
                """
        };
        var output = Subgraphs.Port(false, "Output", "Layer", 320, 0);
        var graph = new GraphAsset(Guid.NewGuid(), "Draw", new([draw, output], [new(draw.Id, "layer", output.Id, "value")]))
        {
            Kind = GraphKind.Generator
        };
        var clip = new Clip(Guid.NewGuid(), "Splash", ClipKind.Effect, 0, .2) { Generator = new(Guid.NewGuid(), graph.Id) };
        SettingsValues Page(bool red) => new SettingsValues().Set("demo.style",
            JsonSerializer.SerializeToElement(new { red, image = new NanoVideo.Core.Assets.AssetRef<ProjectAsset>(image.Id) }));
        var file = FixtureMedia.Create(root.FullName, new ProjectDocument("Settings", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = [clip] }] },
            Settings = Page(true), Scripts = [helper], Graphs = [graph], Assets = [image],
            Export = new(EncodeMode: HardwareMode.Cpu)
        });
        Assert.Equal(SKColors.Red, await Render(file));
        using var frozen = await VersionExport.FreezeAsync(file, true);
        var saved = await new ProjectVersions(file).SaveAsync("red");
        var changed = file with { Document = file.Document with { Settings = Page(false) } };
        Assert.Equal(SKColors.Blue, await Render(changed));
        Assert.Equal(image.Id, Assert.Single(frozen.File.Document.Assets).Id);
        File.Delete(FixtureMedia.Resolve(file, image));
        Assert.Equal(SKColors.Red, await Render(frozen.File));
        var video = Path.Combine(root.FullName, "settings.mp4");
        await VideoExport.RunAsync(changed, video, default, trusted: true, versionId: saved.Id);
        var color = await Center(video);
        Assert.True(color.Red > 200 && color.Blue < 50, color.ToString());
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
        return new(Guid.NewGuid(), AssetKind.Image, path);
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
