using System.Text.Json;
using NanoVideo.Application.Projects;
using NanoVideo.Core.Projects;
using NanoVideo.Pipeline;
using NanoVideo.Timeline;
using SkiaSharp;

namespace NanoVideo.Export.Tests;

public sealed class CompositionInstanceTests
{
    [Theory]
    [InlineData(".ttc")]
    [InlineData(".otc")]
    public async Task InstanceSystemFamilyProjectFontAndUnpublishedTextProduceTheirOwnPixels(string extension)
    {
        var directory = Directory.CreateTempSubdirectory("nv-instance-text-");
        try
        {
            // Exercise a real project font without shipping a platform font or assuming where fonts are installed.
            var family = SKFontManager.Default.FontFamilies.FirstOrDefault(name =>
                name.Contains("Mono", StringComparison.OrdinalIgnoreCase) || name is "Consolas" or "Menlo" or "Courier New");
            Assert.NotNull(family);
            using var face = SKTypeface.FromFamilyName(family);
            using var stream = face.OpenStream(out var index);
            using var data = SKData.Create(stream);
            var font = new ProjectResource(Guid.NewGuid(), "Assets/Local" + extension);
            directory.CreateSubdirectory("Assets");
            File.WriteAllBytes(Path.Combine(directory.FullName, font.Path), data.ToArray());
            var title = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 1)
            {
                Text = new("Wi") { FontSize = 30, FontAssetId = font.Id, FaceIndex = index }
            };
            var child = Timeline("Card", title);
            var inherited = new Clip(Guid.NewGuid(), "Original", ClipKind.Composition, 0, 1) { CompositionId = child.Id };
            var system = CompositionProperties.Change(inherited, new(new(title.Id, "Family")),
                p => p with { Text = SKTypeface.Default.FamilyName }) with { Id = Guid.NewGuid(), Start = 1 };
            var project = CompositionProperties.Change(system, new(new(title.Id, "FontAssetId")),
                p => p with { FontAssetId = font.Id }) with { Id = Guid.NewGuid(), Start = 2 };
            project = CompositionProperties.Change(project, new(new(title.Id, "FaceIndex")), p => p with { Value = index });
            var legacy = inherited with { Id = Guid.NewGuid(), Start = 3, TextOverrides = new() { [title.Id] = "i" } };
            var main = Timeline("Show", inherited, system, project, legacy);
            var document = new ProjectDocument(main.Name, 64, 64, main.FrameRate)
            {
                TimelineId = main.Id, TimelineName = main.Name, Timelines = [main, child], Sequence = main.Sequence,
                Resources = [font]
            };
            var file = new ProjectFile(Path.Combine(directory.FullName, "Show.nvproj"), document);
            using var pipeline = await FramePipeline.LoadAsync(file, default, false);
            async Task<byte[]> Pixels(long frame)
            {
                var draw = await pipeline.EvaluateAsync(new(frame, main.FrameRate), default);
                using var image = new SKBitmap(64, 64);
                using var canvas = new SKCanvas(image);
                canvas.Clear(SKColors.Transparent);
                draw(canvas);
                return image.Bytes;
            }
            var source = await Pixels(0);
            Assert.NotEqual(source, await Pixels(30));
            Assert.Equal(source, await Pixels(60));
            Assert.NotEqual(source, await Pixels(90));
            Assert.Equal(source, await Pixels(0));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public async Task SeparateInstancesRenderTheirOwnMaterialBeforeAndAfterChildSnapshotsAndSeeking()
    {
        var material = new MaterialAsset(Guid.NewGuid(), Guid.NewGuid()) { Values = new() { ["level"] = [.9f] } };
        var effect = new EffectInstance(Guid.NewGuid(), Guid.Empty)
        {
            Material = new(material.Id), Parameters = new() { ["level"] = .5 }
        };
        var layer = new Clip(Guid.NewGuid(), "Red", ClipKind.Shape, 0, 2)
        {
            Shape = new() { Fill = 0xFFFF0000 }, Effects = [effect]
        };
        var child = Timeline("Card", layer);
        Clip Instance(int start) => new(Guid.NewGuid(), child.Name, ClipKind.Composition, start, 1) { CompositionId = child.Id };
        var reference = new CompositionAddress(new(effect.Id, "level"));
        var a = CompositionProperties.Change(Instance(0), reference, edit => edit with { Value = .25, Offset = .125 });
        var b = CompositionProperties.Change(Instance(1), reference, edit => edit with
        {
            Keys = [new(0, .5), new(1, 1)],
            LocalDrivers = [new(Guid.NewGuid(), DriverOperation.Multiply) { Value = .5 }]
        });
        var original = Instance(2);
        var main = Timeline("Programme", a, b, original);
        var document = new ProjectDocument(main.Name, 64, 64, main.FrameRate)
        {
            TimelineId = main.Id, TimelineName = main.Name, Timelines = [main, child], Sequence = main.Sequence,
            Scripts = [new(material.ShaderId, "Shader", "Grade", """
                Texture2D<float4> inputLayer;
                float level;
                float4 PSMain(float4 pos : SV_Position) : SV_Target
                {
                    float4 rgba = inputLayer.Load(int3(pos.xy, 0));
                    return float4(rgba.r * level, rgba.gba);
                }
                """, []) { Path = "Assets/Grade.hlsl" }],
            Resources = [new(material.Id, "Assets/Grade.nvmat", JsonSerializer.Serialize(material))]
        };
        var directory = Directory.CreateTempSubdirectory("nv-instance-preview-");
        try
        {
            var file = new ProjectFile(Path.Combine(directory.FullName, "Test.nvproj"), document);
            using var pipeline = await FramePipeline.LoadAsync(file, default, true);
            async Task<int> Red(long frame)
            {
                var draw = await pipeline.EvaluateAsync(new(frame, main.FrameRate), default);
                using var image = new SKBitmap(64, 64);
                using var canvas = new SKCanvas(image);
                draw(canvas);
                return image.GetPixel(32, 32).Red;
            }
            Assert.InRange(await Red(0), 95, 97);
            Assert.InRange(await Red(30), 63, 65);
            Assert.InRange(await Red(45), 95, 97);
            Assert.InRange(await Red(60), 127, 129);
            Assert.InRange(await Red(30), 63, 65);
            var edited = child with
            {
                Sequence = TimelineProperties.ChangeEffect(child.Sequence, effect.Id,
                    e => e with { Parameters = new(e.Parameters) { ["level"] = .75 } })
            };
            Assert.True(pipeline.TryUpdateVisuals(document with { Timelines = [main, edited] }));
            Assert.InRange(await Red(60), 190, 192);
            Assert.InRange(await Red(30), 63, 65);
            Assert.InRange(await Red(0), 95, 97);
            var different = TimelineProperties.ChangeClip(main.Sequence, original.Id,
                clip => CompositionProperties.Change(clip, reference, p => p with { Value = .1 }));
            Assert.False(pipeline.TryUpdateVisuals(document with { Sequence = different }));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void RelativePositionFollowsAnimatedSourceWhileManualValueStaysFixed()
    {
        var text = new Clip(Guid.NewGuid(), "Title", ClipKind.Text, 0, 2)
        {
            Text = new("Title"), Transform = new() { Position = new(960, 540) },
            Curves = [new("Position", [new(0, new Vector2(960, 540)), new(1, new Vector2(960, 600))])]
        };
        var child = Timeline("Title", text);
        var instance = new Clip(Guid.NewGuid(), "Program", ClipKind.Composition, 0, 2) { CompositionId = child.Id };
        var reference = new CompositionAddress(new(text.Id, "Position"));
        var relative = CompositionProperties.Change(instance, reference, p => p with { Offset = new(0, -24) });
        var fixedPosition = CompositionProperties.Change(instance, reference, p => p with { Value = new(960, 516), Keys = [] });
        var document = ProjectDocument.CreateDefault("Show") with { Timelines = [child] };
        double Y(Clip clip, double time) => new PropertyFrame(CompositionGraph.Resolve(document, clip).Sequence, time)
            .Transform(text.Id).Y;
        Assert.Equal(516, Y(relative, 0));
        Assert.Equal(576, Y(relative, 1));
        Assert.Equal(516, Y(fixedPosition, 1));
        Assert.Equal(600, Y(instance, 1));
    }

    private static TimelineDocument Timeline(string name, params Clip[] clips) =>
        new(Guid.NewGuid(), name, "", 64, 64, new(30))
        {
            Sequence = new() { Tracks = [new(Guid.NewGuid(), "Track", TrackKind.Standard) { Clips = clips }] }
        };
}
